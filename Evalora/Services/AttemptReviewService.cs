using System.Globalization;
using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services;

/// <summary>
/// Manual grading and permanent deletion of submitted attempts. Every
/// operation checks the reviewer here, on the server:
/// Admins (and the Super Admin, who is also an Admin) may act on any
/// submission; Teachers only on submissions to their own assessment links.
/// A submission the reviewer may not see is reported as not found, so its
/// existence is not revealed.
/// </summary>
public class AttemptReviewService
{
    private readonly EvaloraDbContext _db;
    private readonly ActivityLog _log;
    private readonly TimeProvider _time;
    private readonly ILogger<AttemptReviewService> _logger;

    public AttemptReviewService(EvaloraDbContext db, ActivityLog log, TimeProvider time, ILogger<AttemptReviewService> logger)
    {
        _db = db;
        _log = log;
        _time = time;
        _logger = logger;
    }

    public sealed record Reviewer(string UserId, bool IsAdmin, bool IsTeacher)
    {
        public static Reviewer? From(ClaimsPrincipal user)
        {
            var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(id)) return null;
            var isAdmin = user.IsInRole(Roles.Admin) || user.IsInRole(Roles.SuperAdmin);
            var isTeacher = user.IsInRole(Roles.Teacher);
            return isAdmin || isTeacher ? new Reviewer(id, isAdmin, isTeacher) : null;
        }
    }

    /// <summary>Submitted attempts this reviewer may see and change.</summary>
    public IQueryable<TestAttempt> Reviewable(Reviewer reviewer)
    {
        var query = _db.TestAttempts.Where(a => a.IsCompleted && a.SubmittedAt != null);
        if (!reviewer.IsAdmin)
        {
            var userId = reviewer.UserId;
            query = query.Where(a => a.TeacherAssessment != null && a.TeacherAssessment.TeacherId == userId);
        }
        return query;
    }

    public enum Outcome { Saved, NotFound, Invalid, Failed }

    public sealed record GradeResult(Outcome Outcome, string? Error = null, string? Field = null);

    /// <summary>
    /// Parses the points typed by a reviewer: invariant digits, at most two
    /// decimal places (the column's scale), between 0 and the question's marks.
    /// </summary>
    public static (decimal? Points, string? Error) ParsePoints(string? raw, decimal max)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, "Enter the points to award.");
        if (!decimal.TryParse(raw.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var points))
            return (null, "Enter the points as a number, for example 0.5.");
        if (points < 0) return (null, "Points can't be negative.");
        if (points > max) return (null, $"Points can't be more than the question's {max.ToString("0.##", CultureInfo.InvariantCulture)}.");
        if (decimal.Round(points, 2) != points) return (null, "Use at most two decimal places.");
        return (points, null);
    }

    /// <summary>Overrides one answer's grade and recalculates the attempt's score.</summary>
    public Task<GradeResult> SetGradeAsync(Reviewer reviewer, int attemptId, int answerId, bool isCorrect, string? rawPoints) =>
        ChangeGradeAsync(reviewer, attemptId, answerId, (answer, question, number) =>
        {
            var (points, error) = ParsePoints(rawPoints, question.Marks);
            if (points is not decimal awarded) return error;

            var before = Describe(answer, question);
            answer.SetManualGrade(isCorrect, awarded, reviewer.UserId, _time.GetUtcNow().UtcDateTime);
            _log.Add(reviewer.UserId, "attempt.grade", "TestAttempt", attemptId.ToString(CultureInfo.InvariantCulture),
                $"Changed the grade of question {number} from {before} to {Describe(answer, question)} (manual override).");
            return null;
        });

    /// <summary>Removes the override so the automatic grade applies again.</summary>
    public Task<GradeResult> ResetGradeAsync(Reviewer reviewer, int attemptId, int answerId) =>
        ChangeGradeAsync(reviewer, attemptId, answerId, (answer, question, number) =>
        {
            if (!answer.HasManualOverride) return null;
            var before = Describe(answer, question);
            answer.ClearManualGrade();
            _log.Add(reviewer.UserId, "attempt.grade-reset", "TestAttempt", attemptId.ToString(CultureInfo.InvariantCulture),
                $"Restored the automatic grade of question {number}: {before} back to {Describe(answer, question)}.");
            return null;
        });

    private static string Describe(SubmissionAnswer a, AttemptQuestion q) =>
        $"{(a.IsCorrect ? "correct" : "incorrect")}, {a.AwardedMarks.ToString("0.##", CultureInfo.InvariantCulture)}/{q.Marks.ToString("0.##", CultureInfo.InvariantCulture)}";

    private async Task<GradeResult> ChangeGradeAsync(
        Reviewer reviewer, int attemptId, int answerId,
        Func<SubmissionAnswer, AttemptQuestion, int, string?> apply)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // Serialises with submission, other grade changes and deletion.
            await LockAsync(attemptId);

            var attempt = await Reviewable(reviewer)
                .Include(a => a.Questions)
                .Include(a => a.Answers)
                .FirstOrDefaultAsync(a => a.Id == attemptId);
            var answer = attempt?.Answers.FirstOrDefault(a => a.Id == answerId);
            if (attempt is null || answer is null) return new GradeResult(Outcome.NotFound);

            var question = attempt.Questions.Single(q => q.Id == answer.AttemptQuestionId);
            var error = apply(answer, question, question.SortOrder);
            if (error is not null) return new GradeResult(Outcome.Invalid, error, "points");

            Recalculate(attempt);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new GradeResult(Outcome.Saved);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Grade change failed for attempt {AttemptId}.", attemptId);
            _db.ChangeTracker.Clear();
            return new GradeResult(Outcome.Failed, "The grade couldn't be saved. Please try again.");
        }
    }

    /// <summary>
    /// Score = sum of effective awarded marks; MaxScore = sum of the attempt's
    /// question marks (the attempt's own snapshot). Same rule as submission.
    /// </summary>
    public static void Recalculate(TestAttempt attempt)
    {
        attempt.Score = attempt.Answers.Sum(a => a.AwardedMarks);
        attempt.MaxScore = attempt.Questions.Sum(q => q.Marks);
    }

    public enum DeleteOutcome { Deleted, NotFound, Failed }

    public sealed record DeleteResult(DeleteOutcome Outcome, int? TestId = null, int? TeacherAssessmentId = null);

    /// <summary>
    /// Permanently deletes one submitted attempt: its answers, its own
    /// question snapshots (AttemptQuestions, one set per attempt), then the
    /// attempt row, in one transaction. Questions, options, accepted answers,
    /// tests, versions, version questions, teacher links and other attempts
    /// are never touched: every statement is filtered by this attempt's id,
    /// and all foreign keys to attempts are RESTRICT, so nothing cascades.
    /// </summary>
    public async Task<DeleteResult> DeleteAsync(Reviewer reviewer, int attemptId)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // A second, concurrent delete waits here, then finds nothing.
            await LockAsync(attemptId);

            var attempt = await Reviewable(reviewer)
                .AsNoTracking()
                .Select(a => new { a.Id, a.TestId, a.TeacherAssessmentId })
                .FirstOrDefaultAsync(a => a.Id == attemptId);
            if (attempt is null) return new DeleteResult(DeleteOutcome.NotFound);

            await _db.SubmissionAnswers.Where(a => a.TestAttemptId == attemptId).ExecuteDeleteAsync();
            await _db.AttemptQuestions.Where(q => q.TestAttemptId == attemptId).ExecuteDeleteAsync();
            var deleted = await _db.TestAttempts.Where(a => a.Id == attemptId).ExecuteDeleteAsync();
            if (deleted != 1)
                throw new InvalidOperationException($"Expected to delete one attempt, deleted {deleted}.");

            // Minimal audit: who, when (CreatedAt) and which attempt. No
            // student name, email or answers.
            _log.Add(reviewer.UserId, "attempt.deleted", "TestAttempt", attemptId.ToString(CultureInfo.InvariantCulture),
                $"Permanently deleted submission #{attemptId} (assessment #{attempt.TestId}).");
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new DeleteResult(DeleteOutcome.Deleted, attempt.TestId, attempt.TeacherAssessmentId);
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException or Npgsql.NpgsqlException)
        {
            // Disposing the transaction rolls back every statement above.
            _logger.LogError(ex, "Deleting attempt {AttemptId} failed and was rolled back.", attemptId);
            _db.ChangeTracker.Clear();
            return new DeleteResult(DeleteOutcome.Failed);
        }
    }

    private Task LockAsync(int attemptId) =>
        _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM evalora.\"TestAttempts\" WHERE \"Id\" = {attemptId} FOR UPDATE");
}
