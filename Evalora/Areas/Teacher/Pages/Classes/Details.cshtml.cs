using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages.Classes;

/// <summary>Submissions of one of the teacher's classes, across all of the teacher's assessment links.</summary>
[Authorize(Roles = "Teacher")]
public class DetailsModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly StudentClassService _classes;

    public DetailsModel(EvaloraDbContext db, StudentClassService classes)
    {
        _db = db;
        _classes = classes;
    }

    public StudentClass Class { get; private set; } = null!;
    public List<ClassResults.Row> Rows { get; private set; } = new();
    public ClassResults.Stats Stats { get; private set; } = ClassResults.Stats.Of([]);

    /// <summary>Per assessment link: (link id, title, stats).</summary>
    public List<(int LinkId, string Title, ClassResults.Stats Stats)> ByAssessment { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync(int id)
    {
        if (!await LoadAsync(id)) return NotFound();
        return File(ClassResults.ToCsv(Rows, includeAssessment: true), "text/csv; charset=utf-8",
            $"class-{ClassResults.Slug(Class.Name)}-results.csv");
    }

    private async Task<bool> LoadAsync(int id)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var cls = await _classes.OwnedBy(teacherId).AsNoTracking().Include(c => c.Level).FirstOrDefaultAsync(c => c.Id == id);
        if (cls is null) return false;
        Class = cls;

        // Only the teacher's own links: a class always belongs to the link's
        // teacher, but the filter keeps this page safe on its own.
        var raw = await _db.TestAttempts.AsNoTracking()
            .Where(a => a.StudentClassId == id && a.IsCompleted && a.SubmittedAt != null &&
                        a.TeacherAssessment != null && a.TeacherAssessment.TeacherId == teacherId)
            .Select(a => new { a.Id, a.StudentName, a.StudentEmail, LinkId = a.TeacherAssessmentId!.Value, a.Test.Title,
                Score = a.Score ?? 0m, MaxScore = a.MaxScore ?? 0m, SubmittedAt = a.SubmittedAt!.Value, a.ScoreSharingConsent })
            .ToListAsync();

        Rows = raw.Select(a => new ClassResults.Row(a.Id, a.StudentName, a.StudentEmail, id, cls.Name, a.Title,
            a.Score, a.MaxScore, a.SubmittedAt, a.ScoreSharingConsent)).ToList();
        Stats = ClassResults.Stats.Of(Rows);
        var linkOf = raw.ToDictionary(a => a.Id, a => a.LinkId);
        ByAssessment = Rows.GroupBy(r => linkOf[r.AttemptId])
            .Select(g => (g.Key, g.First().Assessment ?? "", ClassResults.Stats.Of(g.ToList())))
            .OrderBy(g => g.Item2).ToList();
        return true;
    }
}
