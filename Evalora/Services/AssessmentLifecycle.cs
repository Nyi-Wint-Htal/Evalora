using Evalora.Data;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services;

/// <summary>
/// What an administrator can do with an assessment after creating it:
/// save a new configuration (a new version once students have used the current one),
/// unpublish, archive and restore, duplicate, and delete an unused one.
/// Student results are never changed: each attempt keeps a copy of its questions.
/// </summary>
public class AssessmentLifecycle
{
    private readonly EvaloraDbContext _db;
    private readonly ActivityLog _log;

    public AssessmentLifecycle(EvaloraDbContext db, ActivityLog log)
    {
        _db = db;
        _log = log;
    }

    public sealed record Result(bool Ok, string Message, int? Id = null);

    public sealed record RuleInput(string QuestionType, int QuestionCount, decimal MarksPerQuestion);

    /// <summary>
    /// Saves the question format and time limit. While the latest version has no
    /// attempts it is updated in place; otherwise a new version is added, so attempts
    /// already started (or finished) keep the version they began with.
    /// </summary>
    public async Task<(TestVersion Version, bool IsNew)> SaveConfigurationAsync(Test test, IEnumerable<RuleInput> rules, int? timeLimitMinutes)
    {
        var latest = await _db.TestVersions.Where(v => v.TestId == test.Id)
            .OrderByDescending(v => v.VersionNumber).FirstOrDefaultAsync();
        var used = latest != null && await _db.TestAttempts.AnyAsync(a => a.TestVersionId == latest.Id);
        var isNew = latest == null || used;
        var version = latest;
        if (isNew)
        {
            version = new TestVersion
            {
                TestId = test.Id,
                VersionNumber = (latest?.VersionNumber ?? 0) + 1,
                Title = test.Title,
                Description = test.Description,
                PublishedAt = DateTime.UtcNow
            };
            _db.TestVersions.Add(version);
            await _db.SaveChangesAsync();
        }
        else
        {
            _db.TestFormatRules.RemoveRange(await _db.TestFormatRules.Where(r => r.TestVersionId == version!.Id).ToListAsync());
            if (test.IsPublished) version!.PublishedAt = DateTime.UtcNow;
        }

        foreach (var rule in rules.Where(r => r.QuestionCount > 0))
        {
            _db.TestFormatRules.Add(new TestFormatRule
            {
                TestId = test.Id,
                TestVersionId = version!.Id,
                QuestionType = rule.QuestionType,
                QuestionCount = rule.QuestionCount,
                MarksPerQuestion = rule.MarksPerQuestion
            });
        }
        test.TimeLimitMinutes = timeLimitMinutes;
        test.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return (version!, isNew && latest != null);
    }

    public async Task<Result> UnpublishAsync(int id, string actorId)
    {
        var test = await _db.Tests.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return new(false, "The assessment could not be found.");
        if (!test.IsPublished) return new(false, "This assessment is not published.");
        test.IsPublished = false;
        test.UpdatedAt = DateTime.UtcNow;
        _log.Add(actorId, "assessment.unpublished", "Test", id.ToString(), $"Unpublished “{test.Title}”.");
        await _db.SaveChangesAsync();
        return new(true, "Assessment unpublished. Students can't start it now; anyone already taking it can finish. Publish it again from Review & publish.", id);
    }

    public async Task<Result> ArchiveAsync(int id, string actorId)
    {
        var test = await _db.Tests.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return new(false, "The assessment could not be found.");
        if (test.IsArchived) return new(false, "This assessment is already archived.");
        test.IsArchived = true;
        test.ArchivedAt = DateTime.UtcNow;
        test.IsPublished = false;
        test.UpdatedAt = DateTime.UtcNow;
        _log.Add(actorId, "assessment.archived", "Test", id.ToString(), $"Archived “{test.Title}”.");
        await _db.SaveChangesAsync();
        return new(true, "Assessment archived. It's hidden from the list and from teachers' libraries, and its results are kept. Find it under Archived.", id);
    }

    public async Task<Result> RestoreAsync(int id, string actorId)
    {
        var test = await _db.Tests.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return new(false, "The assessment could not be found.");
        if (!test.IsArchived) return new(false, "This assessment is not archived.");
        test.IsArchived = false;
        test.ArchivedAt = null;
        test.UpdatedAt = DateTime.UtcNow;
        _log.Add(actorId, "assessment.restored", "Test", id.ToString(), $"Restored “{test.Title}” from the archive.");
        await _db.SaveChangesAsync();
        return new(true, "Assessment restored as a draft. Publish it again when it's ready.", id);
    }

    /// <summary>A draft copy with the same details and the latest question format.</summary>
    public async Task<Result> DuplicateAsync(int id, string actorId)
    {
        var source = await _db.Tests.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (source is null) return new(false, "The assessment could not be found.");
        var latest = await _db.TestVersions.AsNoTracking().Include(v => v.FormatRules)
            .Where(v => v.TestId == id).OrderByDescending(v => v.VersionNumber).FirstOrDefaultAsync();

        var title = source.Title + " (copy)";
        if (title.Length > 200) title = source.Title[..(200 - 7)] + " (copy)";
        await using var tx = await _db.Database.BeginTransactionAsync();
        var copy = new Test
        {
            Title = title,
            Description = source.Description,
            SubjectId = source.SubjectId,
            LevelId = source.LevelId,
            TimeLimitMinutes = source.TimeLimitMinutes,
            CreatedByUserId = actorId,
            IsPublished = false
        };
        _db.Tests.Add(copy);
        await _db.SaveChangesAsync();
        if (latest != null && latest.FormatRules.Count > 0)
        {
            var version = new TestVersion { TestId = copy.Id, VersionNumber = 1, Title = copy.Title, Description = copy.Description };
            _db.TestVersions.Add(version);
            await _db.SaveChangesAsync();
            foreach (var r in latest.FormatRules)
                _db.TestFormatRules.Add(new TestFormatRule
                {
                    TestId = copy.Id, TestVersionId = version.Id, QuestionType = r.QuestionType,
                    QuestionCount = r.QuestionCount, MarksPerQuestion = r.MarksPerQuestion
                });
        }
        _log.Add(actorId, "assessment.duplicated", "Test", copy.Id.ToString(), $"Duplicated “{source.Title}” as “{copy.Title}”.");
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, "Draft copy created. Change anything you need, then publish it.", copy.Id);
    }

    /// <summary>
    /// Why an assessment can't be deleted (it has been used), or null.
    /// Never-used drafts can go, including their saved format.
    /// </summary>
    public async Task<string?> DeleteBlockerAsync(int id)
    {
        if (await _db.TestAttempts.AnyAsync(a => a.TestId == id) || await _db.TeacherAssessments.AnyAsync(a => a.TestId == id))
            return "Teachers have used this assessment, so it's kept with its results. Archive it to hide it instead.";
        if (await _db.TestQuestions.AnyAsync(q => q.TestId == id))
            return "This assessment has questions linked to it, so it's kept.";
        return null;
    }

    public async Task<Result> DeleteAsync(int id, string actorId)
    {
        var test = await _db.Tests.FirstOrDefaultAsync(t => t.Id == id);
        if (test is null) return new(false, "The assessment could not be found.");
        if (await DeleteBlockerAsync(id) is string blocker) return new(false, blocker);
        if (test.IsPublished) return new(false, "Unpublish the assessment before deleting it.");

        await using var tx = await _db.Database.BeginTransactionAsync();
        await _db.TestFormatRules.Where(r => r.TestId == id).ExecuteDeleteAsync();
        await _db.TestVersionQuestions.Where(q => q.TestVersion.TestId == id).ExecuteDeleteAsync();
        await _db.TestVersions.Where(v => v.TestId == id).ExecuteDeleteAsync();
        _db.Tests.Remove(test);
        _log.Add(actorId, "assessment.deleted", "Test", id.ToString(), $"Deleted “{test.Title}”.");
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, "Assessment deleted.");
    }
}
