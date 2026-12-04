using Evalora.Data;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Classes;

/// <summary>Every teacher's classes with their results so far (Admin and Super Admin, read-only).</summary>
[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _db;

    public IndexModel(EvaloraDbContext db) => _db = db;

    [BindProperty(SupportsGet = true, Name = "teacher")]
    public string? TeacherFilter { get; set; }

    /// <summary>"active" (default), "inactive" or "all".</summary>
    [BindProperty(SupportsGet = true, Name = "status")]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    public sealed record Row(int Id, string Name, string TeacherName, string? LevelName, string Code, bool IsActive,
        int Submissions, int Assessments, decimal? Average, DateTime? LastSubmission);

    public List<Row> Rows { get; private set; } = new();
    public List<(string Id, string Name)> TeacherOptions { get; private set; } = new();
    public int TotalClasses { get; private set; }

    public const string Active = "active", Inactive = "inactive", All = "all";

    public async Task OnGetAsync()
    {
        Status = Status is Inactive or All ? Status : Active;

        TeacherOptions = (await _db.StudentClasses.AsNoTracking()
                .Select(c => new { c.TeacherId, Name = c.Teacher!.FullName })
                .Distinct()
                .ToListAsync())
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => (t.TeacherId, t.Name))
            .ToList();
        if (!string.IsNullOrEmpty(TeacherFilter) && TeacherOptions.All(t => t.Id != TeacherFilter))
            TeacherFilter = null;

        var query = _db.StudentClasses.AsNoTracking().AsQueryable();
        TotalClasses = await query.CountAsync();
        if (TeacherFilter is not null) query = query.Where(c => c.TeacherId == TeacherFilter);
        if (Status == Active) query = query.Where(c => c.IsActive);
        else if (Status == Inactive) query = query.Where(c => !c.IsActive);

        var classes = await query
            .Select(c => new { c.Id, c.Name, Teacher = c.Teacher!.FullName, Level = c.Level != null ? c.Level.Name : null, c.Code, c.CodeDisplay, c.IsActive })
            .ToListAsync();

        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            var key = new string(term.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            classes = classes.Where(c => c.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                                         || c.Teacher.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                                         || (key.Length > 0 && c.Code.Contains(key))).ToList();
        }

        var ids = classes.Select(c => c.Id).ToList();
        var attempts = await _db.TestAttempts.AsNoTracking()
            .Where(a => a.StudentClassId != null && ids.Contains(a.StudentClassId.Value) && a.IsCompleted && a.SubmittedAt != null)
            .Select(a => new { ClassId = a.StudentClassId!.Value, a.TestId, Score = a.Score ?? 0m, MaxScore = a.MaxScore ?? 0m, SubmittedAt = a.SubmittedAt!.Value })
            .ToListAsync();
        var byClass = attempts.GroupBy(a => a.ClassId).ToDictionary(g => g.Key, g => g.ToList());

        Rows = classes.Select(c =>
            {
                var list = byClass.GetValueOrDefault(c.Id) ?? [];
                var stats = ClassResults.Stats.Of(list.Select(a => new ClassResults.Row(0, "", "", c.Id, c.Name, null, a.Score, a.MaxScore, a.SubmittedAt)).ToList());
                return new Row(c.Id, c.Name, c.Teacher, c.Level, string.IsNullOrEmpty(c.CodeDisplay) ? c.Code : c.CodeDisplay, c.IsActive,
                    list.Count, list.Select(a => a.TestId).Distinct().Count(), stats.Average,
                    list.Count == 0 ? null : list.Max(a => a.SubmittedAt));
            })
            .OrderBy(r => r.TeacherName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
