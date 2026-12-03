using Evalora.Configuration;
using Evalora.Data;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Evalora.Services;

// All writes to a student attempt (autosave, submit, expiry) go through
// this service. Each operation runs in a transaction that first takes a
// PostgreSQL row lock on the attempt (SELECT ... FOR UPDATE), so
// concurrent requests for the same attempt are applied one at a time and
// always see the latest state. Different attempts never block each other.
public class AttemptSubmissionService
{
    public enum SaveOutcome { Saved, AlreadyCompleted, DeadlinePassed, NotFound, Conflict }

    public enum SubmitOutcome { Completed, AlreadyCompleted, NoQuestions, NotFound, Conflict }

    private readonly EvaloraDbContext _context;
    private readonly AssessmentOptions _options;
    private readonly ILogger<AttemptSubmissionService> _logger;

    public AttemptSubmissionService(
        EvaloraDbContext context,
        IOptions<AssessmentOptions> options,
        ILogger<AttemptSubmissionService> logger)
    {
        _context = context;
        _options = options.Value;
        _logger = logger;
    }

    public TimeSpan GracePeriod =>
        TimeSpan.FromSeconds(Math.Max(0, _options.SubmissionGraceSeconds));

    public bool IsBeyondGrace(TestAttempt attempt, DateTime utcNow) =>
        attempt.DeadlineAt.HasValue &&
        utcNow >= attempt.DeadlineAt.Value + GracePeriod;

    public async Task<SaveOutcome> SaveProgressAsync(
        int attemptId,
        IDictionary<int, string> answers)
    {
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var attempt = await LockAndLoadAsync(attemptId);

            if (attempt == null)
                return SaveOutcome.NotFound;

            if (attempt.IsCompleted)
                return SaveOutcome.AlreadyCompleted;

            var now = DateTime.UtcNow;

            // Once the deadline passes, autosaves stop; the timeout
            // submission (within the grace period) finalises the attempt.
            if (attempt.DeadlineAt.HasValue && now >= attempt.DeadlineAt.Value)
                return SaveOutcome.DeadlinePassed;

            foreach (var question in attempt.Questions)
            {
                answers.TryGetValue(question.Id, out var answerJson);

                var saved = attempt.Answers
                    .FirstOrDefault(a => a.AttemptQuestionId == question.Id);

                if (saved == null)
                {
                    saved = new SubmissionAnswer
                    {
                        TestAttemptId = attempt.Id,
                        AttemptQuestionId = question.Id
                    };
                    attempt.Answers.Add(saved);
                }

                saved.AnswerDataJson = string.IsNullOrWhiteSpace(answerJson) ? null : answerJson;
                // Autosaved answers remain ungraded until final submission.
                saved.AwardedMarks = 0m;
                saved.IsCorrect = false;
            }

            // Touch the attempt row so the xmin concurrency token changes.
            attempt.LastSavedAt = now;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return SaveOutcome.Saved;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Autosave concurrency conflict for attempt {AttemptId}.", attemptId);
            _context.ChangeTracker.Clear();
            return SaveOutcome.Conflict;
        }
    }

    // Final submission. Idempotent: a second submit for a completed
    // attempt changes nothing.
    public async Task<SubmitOutcome> SubmitAsync(
        int attemptId,
        IDictionary<int, string> postedAnswers,
        bool autoSubmit,
        bool scoreSharingConsent)
    {
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var attempt = await LockAndLoadAsync(attemptId);

            if (attempt == null)
                return SubmitOutcome.NotFound;

            if (attempt.IsCompleted)
                return SubmitOutcome.AlreadyCompleted;

            if (attempt.Questions.Count == 0)
                return SubmitOutcome.NoQuestions;

            var now = DateTime.UtcNow;
            var deadlinePassed = attempt.DeadlineAt.HasValue && now >= attempt.DeadlineAt.Value;

            // After the deadline only the browser's automatic timeout
            // submission may still deliver its final answers, and only
            // within the grace period. Anything else is graded from the
            // answers that were autosaved before the deadline.
            var acceptPosted = !deadlinePassed ||
                               (autoSubmit && !IsBeyondGrace(attempt, now));

            if (!acceptPosted)
            {
                _logger.LogInformation(
                    "Late submission for attempt {AttemptId}; grading autosaved answers only.",
                    attempt.Id);
            }

            Complete(
                attempt,
                acceptPosted ? postedAnswers : new Dictionary<int, string>(),
                scoreSharingConsent,
                now);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return SubmitOutcome.Completed;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Submit concurrency conflict for attempt {AttemptId}.", attemptId);
            _context.ChangeTracker.Clear();
            return SubmitOutcome.Conflict;
        }
    }

    // Finalises an attempt whose deadline and grace period have both
    // passed, using its autosaved answers. Returns true when the attempt
    // is (now) completed.
    public async Task<bool> FinalizeIfExpiredAsync(int attemptId)
    {
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var attempt = await LockAndLoadAsync(attemptId);

            if (attempt == null)
                return false;

            if (attempt.IsCompleted)
                return true;

            var now = DateTime.UtcNow;

            if (!IsBeyondGrace(attempt, now))
                return false;

            Complete(attempt, new Dictionary<int, string>(), scoreSharingConsent: false, now);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation("Attempt {AttemptId} finalised after its deadline.", attempt.Id);

            return true;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _logger.LogWarning(ex, "Expiry concurrency conflict for attempt {AttemptId}.", attemptId);
            _context.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task<TestAttempt?> LockAndLoadAsync(int attemptId)
    {
        // Blocks until no other transaction holds this attempt's row.
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM evalora.\"TestAttempts\" WHERE \"Id\" = {attemptId} FOR UPDATE");

        return await _context.TestAttempts
            .Include(a => a.Questions)
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId);
    }

    private static void Complete(
        TestAttempt attempt,
        IDictionary<int, string> latestAnswers,
        bool scoreSharingConsent,
        DateTime submittedAt)
    {
        decimal totalScore = 0m;
        var maxScore = attempt.Questions.Sum(q => q.Marks);

        foreach (var question in attempt.Questions.OrderBy(q => q.SortOrder))
        {
            // Prefer the latest payload from the timeout/manual submit.
            // Otherwise retain the most recently autosaved response.
            latestAnswers.TryGetValue(question.Id, out var postedAnswer);
            var existing = attempt.Answers.FirstOrDefault(a => a.AttemptQuestionId == question.Id);

            var answerJson = latestAnswers.ContainsKey(question.Id)
                ? postedAnswer
                : existing?.AnswerDataJson;

            answerJson ??= string.Empty;
            var (isCorrect, awardedMarks) = AnswerGrader.GradeAnswer(question, answerJson);
            totalScore += awardedMarks;

            if (existing == null)
            {
                existing = new SubmissionAnswer
                {
                    TestAttemptId = attempt.Id,
                    AttemptQuestionId = question.Id
                };
                attempt.Answers.Add(existing);
            }

            existing.AnswerDataJson = string.IsNullOrWhiteSpace(answerJson) ? null : answerJson;
            existing.IsCorrect = isCorrect;
            existing.AwardedMarks = awardedMarks;
        }

        attempt.Score = totalScore;
        attempt.MaxScore = maxScore;
        attempt.SubmittedAt = submittedAt;
        attempt.CompletedAt = submittedAt;
        attempt.IsCompleted = true;
        attempt.ScoreSharingConsent = scoreSharingConsent;
        attempt.ConsentUpdatedAt = scoreSharingConsent ? submittedAt : null;
    }
}
