using Evalora.Ui;
using System.Security.Claims;
using Evalora.Data;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Passages;

/// <summary>Reading passages shared by a group of questions.</summary>
[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly PassageService _passages;

    public IndexModel(EvaloraDbContext db, PassageService passages)
    {
        _db = db;
        _passages = passages;
    }

    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? SubjectId { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? LevelId { get; set; }

    public List<SelectListItem> Subjects { get; private set; } = new();
    public List<SelectListItem> Levels { get; private set; } = new();

    public sealed record Row(int Id, string? Title, string Preview, string Subject, string Level, bool IsActive,
        int QuestionCount, int ActiveQuestionCount, DateTime UpdatedAt);

    public List<Row> Rows { get; private set; } = new();

    public int AllCount { get; private set; }

    public bool IsFiltered => !string.IsNullOrWhiteSpace(Search) || SubjectId != null || LevelId != null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (FilterMemory.Restore(HttpContext, "ev-passage-filters") is { } restore) return LocalRedirect(restore);

        Subjects = await _db.Subjects.AsNoTracking().OrderBy(s => s.Name)
            .Select(s => new SelectListItem(s.Name, s.Id.ToString())).ToListAsync();
        Levels = await _db.Levels.AsNoTracking().OrderBy(l => l.Name)
            .Select(l => new SelectListItem(l.Name, l.Id.ToString())).ToListAsync();
        AllCount = await _db.Passages.CountAsync();

        var query = _db.Passages.AsNoTracking();
        if (SubjectId is int s) query = query.Where(p => p.SubjectId == s);
        if (LevelId is int l) query = query.Where(p => p.LevelId == l);
        if (!string.IsNullOrWhiteSpace(Search))
        {
            var pattern = "%" + Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(p => EF.Functions.ILike(p.Text, pattern) || (p.Title != null && EF.Functions.ILike(p.Title, pattern)));
        }

        var rows = await query
            .OrderByDescending(p => p.UpdatedAt)
            .Select(p => new
            {
                p.Id, p.Title, p.Text, Subject = p.Subject.Name, Level = p.Level.Name, p.IsActive,
                Count = p.Questions.Count(), Active = p.Questions.Count(q => q.IsActive), p.UpdatedAt
            })
            .Take(200)
            .ToListAsync();
        Rows = rows.Select(r => new Row(r.Id, r.Title, PassageService.Preview(r.Text), r.Subject, r.Level, r.IsActive,
            r.Count, r.Active, r.UpdatedAt)).ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var result = await _passages.DeleteAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "");
        TempData[result.Deleted ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToPage();
    }
}
