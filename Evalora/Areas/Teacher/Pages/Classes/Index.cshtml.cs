using System.Security.Claims;
using Evalora.Data;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages.Classes;

/// <summary>The signed-in teacher's classes and their codes. Every handler is scoped to the owner.</summary>
[Authorize(Roles = "Teacher")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly StudentClassService _classes;

    public IndexModel(EvaloraDbContext db, StudentClassService classes)
    {
        _db = db;
        _classes = classes;
    }

    public sealed record ClassRow(int Id, string Name, int? LevelId, string? LevelName, string Code, bool IsActive, DateTime CreatedAt, DateTime CodeChangedAt, int Submissions);
    public sealed record LevelOption(int Id, string Name);

    public List<ClassRow> Rows { get; private set; } = new();
    public List<LevelOption> Levels { get; private set; } = new();

    [BindProperty] public string? Name { get; set; }
    [BindProperty] public int? LevelId { get; set; }

    /// <summary>Which class's edit form failed validation (to reopen it), 0 for the create form.</summary>
    public int? FailedFormId { get; private set; }
    public string? FormError { get; private set; }

    private string TeacherId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var result = await _classes.CreateAsync(TeacherId, Name, LevelId);
        if (!result.Ok)
        {
            FailedFormId = 0;
            FormError = result.Error;
            ModelState.AddModelError(nameof(Name), result.Error ?? "The class wasn't created.");
            await LoadAsync();
            return Page();
        }
        TempData["SuccessMessage"] = $"Class “{result.Class!.Name}” created. Its code is {StudentClassService.Format(result.Class.Code)}.";
        return RedirectToPage(null, null, null, $"class-{result.Class.Id}");
    }

    public async Task<IActionResult> OnPostUpdateAsync(int id)
    {
        var result = await _classes.UpdateAsync(TeacherId, id, Name, LevelId);
        if (result.Class is null) return NotFound();
        if (!result.Ok)
        {
            FailedFormId = id;
            FormError = result.Error;
            await LoadAsync();
            return Page();
        }
        TempData["SuccessMessage"] = $"Class “{result.Class.Name}” saved.";
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    public Task<IActionResult> OnPostDeactivateAsync(int id) => SetActiveAsync(id, false);
    public Task<IActionResult> OnPostActivateAsync(int id) => SetActiveAsync(id, true);

    private async Task<IActionResult> SetActiveAsync(int id, bool active)
    {
        var result = await _classes.SetActiveAsync(TeacherId, id, active);
        if (!result.Ok) return NotFound();
        TempData["SuccessMessage"] = active
            ? $"“{result.Class!.Name}” is active. Students can use its code again."
            : $"“{result.Class!.Name}” is deactivated. Its code no longer starts new attempts.";
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    public async Task<IActionResult> OnPostRegenerateAsync(int id)
    {
        var result = await _classes.RegenerateAsync(TeacherId, id);
        if (!result.Ok) return NotFound();
        TempData["SuccessMessage"] = $"New code for “{result.Class!.Name}”: {StudentClassService.Format(result.Class.Code)}. The old code no longer works.";
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    private async Task LoadAsync()
    {
        Rows = await _classes.OwnedBy(TeacherId).AsNoTracking()
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.Name)
            .Select(c => new ClassRow(c.Id, c.Name, c.LevelId, c.Level != null ? c.Level.Name : null, c.Code, c.IsActive, c.CreatedAt, c.CodeChangedAt,
                c.Attempts.Count(a => a.IsCompleted && a.SubmittedAt != null)))
            .ToListAsync();
        Levels = await _db.Levels.AsNoTracking().Where(l => l.IsActive).OrderBy(l => l.Name)
            .Select(l => new LevelOption(l.Id, l.Name)).ToListAsync();
        // A class may sit on a level that was later retired: keep it selectable.
        foreach (var r in Rows.Where(r => r.LevelId is int l && Levels.All(x => x.Id != l)))
            Levels.Add(new LevelOption(r.LevelId!.Value, r.LevelName + " (inactive)"));
    }
}
