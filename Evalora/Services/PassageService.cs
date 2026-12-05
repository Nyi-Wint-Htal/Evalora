using Evalora.Data;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services;

/// <summary>Saving, ordering and deleting reading passages.</summary>
public class PassageService
{
    public const int TitleMaxLength = 200;

    private readonly EvaloraDbContext _db;
    private readonly ActivityLog _log;

    public PassageService(EvaloraDbContext db, ActivityLog log)
    {
        _db = db;
        _log = log;
    }

    public sealed record Result(bool Deleted, string Message);

    /// <summary>First words of a passage, for lists and pickers.</summary>
    public static string Preview(string text, int length = 140)
    {
        var flat = string.Join(' ', text.Split((char[])['\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= length ? flat : flat[..length].TrimEnd() + "…";
    }

    /// <summary>How a passage is named in pickers: its title, or the start of its text.</summary>
    public static string Label(string? title, string text) =>
        string.IsNullOrWhiteSpace(title) ? Preview(text, 70) : title!;

    /// <summary>Validation problems for a passage form, keyed by field.</summary>
    public static IEnumerable<(string Field, string Message)> Problems(string? title, string? text)
    {
        if ((title ?? "").Trim().Length > TitleMaxLength)
            yield return ("Input.Title", $"The title can be up to {TitleMaxLength} characters.");
        if (string.IsNullOrWhiteSpace(text))
            yield return ("Input.Text", "Please enter the passage text.");
        else if (text.Length > Evalora.Ui.QuestionTextLayout.MaxLength)
            yield return ("Input.Text", $"The passage can be up to {Evalora.Ui.QuestionTextLayout.MaxLength:N0} characters.");
    }

    /// <summary>Questions follow their passage's subject and level, so the passage and its questions are always drawn together.</summary>
    public async Task SyncQuestionsAsync(Passage passage)
    {
        await _db.Questions
            .Where(q => q.PassageId == passage.Id && (q.SubjectId != passage.SubjectId || q.LevelId != passage.LevelId))
            .ExecuteUpdateAsync(u => u
                .SetProperty(q => q.SubjectId, passage.SubjectId)
                .SetProperty(q => q.LevelId, passage.LevelId)
                .SetProperty(q => q.UpdatedAt, DateTime.UtcNow));
    }

    /// <summary>Passages for the question editor's picker (all of them; inactive ones are marked).</summary>
    public async Task<List<Evalora.Ui.PassageOption>> OptionsAsync()
    {
        var rows = await _db.Passages.AsNoTracking()
            .OrderBy(p => p.Title ?? p.Text)
            .Select(p => new { p.Id, p.Title, p.Text, p.SubjectId, p.LevelId, p.IsActive, Subject = p.Subject.Name, Level = p.Level.Name })
            .ToListAsync();
        return rows.Select(p => new Evalora.Ui.PassageOption(p.Id,
            $"{Label(p.Title, p.Text)} · {p.Subject} · {p.Level}{(p.IsActive ? "" : " (inactive)")}",
            p.SubjectId, p.LevelId, p.IsActive, p.Title, p.Text)).ToList();
    }

    /// <summary>The position for a question newly added to a passage (after the others).</summary>
    public async Task<int> NextOrderAsync(int passageId) =>
        (await _db.Questions.Where(q => q.PassageId == passageId).MaxAsync(q => (int?)q.PassageOrder) ?? 0) + 1;

    /// <summary>Moves a question one place up (-1) or down (+1) within its passage.</summary>
    public async Task<bool> MoveAsync(int passageId, int questionId, int direction)
    {
        var questions = await _db.Questions
            .Where(q => q.PassageId == passageId)
            .OrderBy(q => q.PassageOrder).ThenBy(q => q.Id)
            .ToListAsync();
        var index = questions.FindIndex(q => q.Id == questionId);
        var target = index + Math.Sign(direction);
        if (index < 0 || target < 0 || target >= questions.Count) return false;
        (questions[index], questions[target]) = (questions[target], questions[index]);
        for (var i = 0; i < questions.Count; i++) questions[i].PassageOrder = i + 1;
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>Why the passage can't be deleted, or null when it can.</summary>
    public async Task<string?> BlockerAsync(int passageId)
    {
        if (!await _db.Passages.AnyAsync(p => p.Id == passageId)) return "The reading passage could not be found.";
        var count = await _db.Questions.CountAsync(q => q.PassageId == passageId);
        return count == 0
            ? null
            : $"This passage still has {count} question{(count == 1 ? "" : "s")}. Delete them or move them to another passage first, or deactivate the passage instead.";
    }

    public async Task<Result> DeleteAsync(int passageId, string actorId)
    {
        if (await BlockerAsync(passageId) is string blocker) return new Result(false, blocker);
        var deleted = await _db.Passages.Where(p => p.Id == passageId).ExecuteDeleteAsync();
        if (deleted == 0) return new Result(false, "The reading passage could not be found.");
        await _log.RecordAsync(actorId, "passage.deleted", "Passage", passageId.ToString(), $"Deleted reading passage {passageId}.");
        return new Result(true, "Reading passage deleted. Past results that used it are unchanged.");
    }
}
