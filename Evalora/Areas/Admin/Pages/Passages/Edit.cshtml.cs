using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Evalora.Services.Accounts;
using Evalora.Ui;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Passages;

/// <summary>Create (no id) or edit a reading passage, and order its questions.</summary>
[Authorize(Roles = "Admin")]
public class EditModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly PassageService _passages;
    private readonly ActivityLog _log;

    public EditModel(EvaloraDbContext db, PassageService passages, ActivityLog log)
    {
        _db = db;
        _passages = passages;
        _log = log;
    }

    public sealed class PassageInput
    {
        public string? Title { get; set; }
        public string Text { get; set; } = string.Empty;
        public int SubjectId { get; set; }
        public int LevelId { get; set; }
        public bool IsActive { get; set; } = true;
    }

    [BindProperty]
    public PassageInput Input { get; set; } = new();

    public int? Id { get; private set; }

    public bool IsNew => Id == null;

    public sealed record QuestionRow(int Id, string Text, string QuestionType, bool IsActive);

    public List<QuestionRow> Questions { get; private set; } = new();

    public List<SelectListItem> Subjects { get; private set; } = new();
    public List<SelectListItem> Levels { get; private set; } = new();

    public string? DeleteBlocker { get; private set; }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        Id = id;
        if (id is int existing)
        {
            var passage = await _db.Passages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == existing);
            if (passage == null) return NotFound();
            Input = new PassageInput
            {
                Title = passage.Title, Text = passage.Text, SubjectId = passage.SubjectId,
                LevelId = passage.LevelId, IsActive = passage.IsActive
            };
        }
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        Id = id;
        Passage? passage = null;
        if (id is int existing)
        {
            passage = await _db.Passages.FirstOrDefaultAsync(p => p.Id == existing);
            if (passage == null) return NotFound();
        }

        foreach (var (field, message) in PassageService.Problems(Input.Title, Input.Text))
            ModelState.AddModelError(field, message);
        // A new passage needs an active subject and level; an existing one may keep its current ones.
        if (!await _db.Subjects.AnyAsync(s => s.Id == Input.SubjectId && (s.IsActive || (passage != null && s.Id == passage.SubjectId))))
            ModelState.AddModelError("Input.SubjectId", "Choose a subject.");
        if (!await _db.Levels.AnyAsync(l => l.Id == Input.LevelId && (l.IsActive || (passage != null && l.Id == passage.LevelId))))
            ModelState.AddModelError("Input.LevelId", "Choose a level.");

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        var now = DateTime.UtcNow;
        passage ??= new Passage { CreatedAt = now };
        passage.Title = string.IsNullOrWhiteSpace(Input.Title) ? null : Input.Title.Trim();
        passage.Text = QuestionTextLayout.Normalize(Input.Text);
        passage.SubjectId = Input.SubjectId;
        passage.LevelId = Input.LevelId;
        passage.IsActive = Input.IsActive;
        passage.UpdatedAt = now;
        if (passage.Id == 0) _db.Passages.Add(passage);
        await _db.SaveChangesAsync();
        await _passages.SyncQuestionsAsync(passage);
        await _log.RecordAsync(ActorId, id == null ? "passage.created" : "passage.updated", "Passage", passage.Id.ToString(),
            $"{(id == null ? "Created" : "Updated")} reading passage {passage.Id}.");

        TempData["SuccessMessage"] = id == null
            ? "Reading passage created. Now add its questions."
            : "Reading passage saved.";
        return RedirectToPage(new { id = passage.Id });
    }

    public async Task<IActionResult> OnPostMoveAsync(int id, int questionId, int direction)
    {
        if (!await _passages.MoveAsync(id, questionId, direction))
            TempData["ErrorMessage"] = "That question can't move further.";
        return Redirect(Url.Page("./Edit", new { id }) + "#passage-questions");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var result = await _passages.DeleteAsync(id, ActorId);
        TempData[result.Deleted ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return result.Deleted ? RedirectToPage("./Index") : RedirectToPage(new { id });
    }

    private async Task LoadAsync()
    {
        Subjects = await _db.Subjects.AsNoTracking()
            .Where(s => s.IsActive || s.Id == Input.SubjectId)
            .OrderBy(s => s.Name)
            .Select(s => new SelectListItem(s.Name, s.Id.ToString()))
            .ToListAsync();
        Levels = await _db.Levels.AsNoTracking()
            .Where(l => l.IsActive || l.Id == Input.LevelId)
            .OrderBy(l => l.Name)
            .Select(l => new SelectListItem(l.Name, l.Id.ToString()))
            .ToListAsync();

        if (Id is int id)
        {
            Questions = await _db.Questions.AsNoTracking()
                .Where(q => q.PassageId == id)
                .OrderBy(q => q.PassageOrder).ThenBy(q => q.Id)
                .Select(q => new QuestionRow(q.Id, q.Text, q.QuestionType, q.IsActive))
                .ToListAsync();
            DeleteBlocker = await _passages.BlockerAsync(id);
        }
    }
}
