using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Classes;

/// <summary>All submissions of one class, across every assessment (Admin and Super Admin, read-only).</summary>
[Authorize(Roles = "Admin")]
public class DetailsModel : PageModel
{
    private readonly EvaloraDbContext _db;

    public DetailsModel(EvaloraDbContext db) => _db = db;

    public StudentClass Class { get; private set; } = null!;
    public string TeacherName { get; private set; } = "";
    public List<ClassResults.Row> Rows { get; private set; } = new();
    public ClassResults.Stats Stats { get; private set; } = ClassResults.Stats.Of([]);

    /// <summary>Per assessment: (test id, title, stats).</summary>
    public List<(int TestId, string Title, ClassResults.Stats Stats)> ByAssessment { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        return File(ClassResults.ToCsv(Rows, includeAssessment: true), "text/csv; charset=utf-8",
            $"class-{ClassResults.Slug(Class.Name)}-{ClassResults.Slug(TeacherName)}-results.csv");
    }

    private async Task<bool> LoadAsync(int id)
    {
        var cls = await _db.StudentClasses.AsNoTracking().Include(c => c.Level).Include(c => c.Teacher)
            .FirstOrDefaultAsync(c => c.Id == id);
        if (cls is null) return false;
        Class = cls;
        TeacherName = cls.Teacher?.FullName ?? "";

        var raw = await _db.TestAttempts.AsNoTracking()
            .Where(a => a.StudentClassId == id && a.IsCompleted && a.SubmittedAt != null)
            .Select(a => new { a.Id, a.StudentName, a.StudentEmail, a.TestId, a.Test.Title,
                Score = a.Score ?? 0m, MaxScore = a.MaxScore ?? 0m, SubmittedAt = a.SubmittedAt!.Value })
            .ToListAsync();

        Rows = raw.Select(a => new ClassResults.Row(a.Id, a.StudentName, a.StudentEmail, id, cls.Name, a.Title,
            a.Score, a.MaxScore, a.SubmittedAt)).ToList();
        Stats = ClassResults.Stats.Of(Rows);
        var testOf = raw.ToDictionary(a => a.Id, a => a.TestId);
        ByAssessment = Rows.GroupBy(r => testOf[r.AttemptId])
            .Select(g => (g.Key, g.First().Assessment ?? "", ClassResults.Stats.Of(g.ToList())))
            .OrderBy(g => g.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
        return true;
    }
}
