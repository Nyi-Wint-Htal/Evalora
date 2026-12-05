using Evalora.Data;
using Evalora.Services.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services;

/// <summary>
/// Deletes a bank question only when nothing depends on it.
/// Past attempts and published versions keep their own copies of each question,
/// so their results are never changed by a delete.
/// </summary>
public class QuestionDeletion
{
    private readonly EvaloraDbContext _db;
    private readonly ActivityLog _log;

    public QuestionDeletion(EvaloraDbContext db, ActivityLog log)
    {
        _db = db;
        _log = log;
    }

    public sealed record Result(bool Deleted, string Message);

    /// <summary>Why the question cannot be deleted, or null when it can.</summary>
    public async Task<string?> BlockerAsync(int questionId)
    {
        var question = await _db.Questions.AsNoTracking()
            .Where(q => q.Id == questionId)
            .Select(q => new { q.SubjectId, q.LevelId, q.QuestionType, q.IsActive })
            .FirstOrDefaultAsync();
        if (question == null) return "The question could not be found.";

        if (await _db.TestQuestions.AnyAsync(tq => tq.QuestionId == questionId))
            return "This question is linked to an assessment. Remove it from the assessment first, or deactivate it instead.";

        // An inactive question is never drawn, so removing it changes nothing for students.
        if (!question.IsActive) return null;

        var remaining = await _db.Questions.CountAsync(q =>
            q.Id != questionId && q.IsActive &&
            q.SubjectId == question.SubjectId && q.LevelId == question.LevelId &&
            q.QuestionType == question.QuestionType);

        // Published assessments draw questions from the bank when a student starts,
        // using the rules of their latest version.
        var blockedTitle = await _db.Tests.AsNoTracking()
            .Where(t => t.IsPublished && t.SubjectId == question.SubjectId && t.LevelId == question.LevelId)
            .Select(t => new
            {
                t.Title,
                Needed = _db.TestFormatRules
                    .Where(r => r.TestId == t.Id && r.QuestionType == question.QuestionType &&
                                r.TestVersionId == _db.TestVersions
                                    .Where(v => v.TestId == t.Id)
                                    .OrderByDescending(v => v.VersionNumber)
                                    .Select(v => v.Id)
                                    .FirstOrDefault())
                    .Sum(r => (int?)r.QuestionCount) ?? 0
            })
            .Where(t => t.Needed > remaining)
            .Select(t => t.Title)
            .FirstOrDefaultAsync();

        return blockedTitle == null
            ? null
            : $"Deleting it would leave too few active questions for the published assessment “{blockedTitle}”, so students could not start it. Add another question of this type first.";
    }

    public async Task<Result> DeleteAsync(int questionId, string actorId)
    {
        var blocker = await BlockerAsync(questionId);
        if (blocker != null) return new Result(false, blocker);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var options = await _db.QuestionOptions.Where(o => o.QuestionId == questionId).ExecuteDeleteAsync();
        var answers = await _db.QuestionAcceptedAnswers.Where(a => a.QuestionId == questionId).ExecuteDeleteAsync();
        var deleted = await _db.Questions.Where(q => q.Id == questionId).ExecuteDeleteAsync();
        if (deleted == 0)
        {
            await transaction.RollbackAsync();
            return new Result(false, "The question could not be found.");
        }

        _log.Add(actorId, "question.deleted", "Question", questionId.ToString(),
            $"Deleted question {questionId} ({options} options, {answers} accepted answers).");
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new Result(true, "Question deleted. Past results that used it are unchanged.");
    }
}
