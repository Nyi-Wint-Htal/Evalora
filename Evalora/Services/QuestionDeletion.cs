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
    private readonly QuestionDraw _draw;

    public QuestionDeletion(EvaloraDbContext db, ActivityLog log, QuestionDraw draw)
    {
        _db = db;
        _log = log;
        _draw = draw;
    }

    public sealed record Result(bool Deleted, string Message);

    /// <summary>Why the question cannot be deleted, or null when it can.</summary>
    public async Task<string?> BlockerAsync(int questionId)
    {
        var question = await _db.Questions.AsNoTracking()
            .Where(q => q.Id == questionId)
            .Select(q => new { q.SubjectId, q.LevelId, q.QuestionType, q.IsActive, q.PassageId })
            .FirstOrDefaultAsync();
        if (question == null) return "The question could not be found.";

        if (await _db.TestQuestions.AnyAsync(tq => tq.QuestionId == questionId))
            return "This question is linked to an assessment. Remove it from the assessment first, or deactivate it instead.";

        // An inactive question is never drawn, so removing it changes nothing for students.
        if (!question.IsActive) return null;

        if (question.PassageId is int passageId)
        {
            // A passage question only matters to the pool when it is the last
            // active question of an active passage (the passage would become unusable).
            var passageUsable = await _db.Passages.AnyAsync(p => p.Id == passageId && p.IsActive);
            var others = await _db.Questions.CountAsync(q => q.PassageId == passageId && q.IsActive && q.Id != questionId);
            if (!passageUsable || others > 0) return null;

            var usableLeft = await _draw.UsablePassages(question.SubjectId, question.LevelId).CountAsync(p => p.Id != passageId);
            var needsPassages = await NeededAsync(question.SubjectId, question.LevelId, QuestionDraw.PassageRule, usableLeft);
            return needsPassages == null
                ? null
                : $"This is the last active question of its reading passage. Deleting it would leave too few reading passages for the published assessment “{needsPassages}”, so students could not start it. Add another question to the passage first.";
        }

        var remaining = await _draw.Standalone(question.SubjectId, question.LevelId)
            .CountAsync(q => q.Id != questionId && q.QuestionType == question.QuestionType);

        var blockedTitle = await NeededAsync(question.SubjectId, question.LevelId, question.QuestionType, remaining);
        return blockedTitle == null
            ? null
            : $"Deleting it would leave too few active questions for the published assessment “{blockedTitle}”, so students could not start it. Add another question of this type first.";
    }

    /// <summary>
    /// Title of a published assessment (same subject and level) whose latest version
    /// needs more than <paramref name="remaining"/> items for <paramref name="ruleType"/>, or null.
    /// Published assessments draw from the bank when a student starts.
    /// </summary>
    private Task<string?> NeededAsync(int subjectId, int levelId, string ruleType, int remaining) =>
        _db.Tests.AsNoTracking()
            .Where(t => t.IsPublished && t.SubjectId == subjectId && t.LevelId == levelId)
            .Select(t => new
            {
                t.Title,
                Needed = _db.TestFormatRules
                    .Where(r => r.TestId == t.Id && r.QuestionType == ruleType &&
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
