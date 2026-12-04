using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Tests;

/// <summary>All submissions of an assessment, from every teacher's link and class (Admin and Super Admin).</summary>
[Authorize(Roles = "Admin")]
public class ResultsModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public ResultsModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public Test? Assessment { get; private set; }

    /// <summary>Class filter: empty = all, "none" = unassigned, or a class id.</summary>
    [BindProperty(SupportsGet = true, Name = "class")]
    public string? ClassFilter { get; set; }

    // Submitted attempts in the current class filter: private staff review.
    public List<StudentResult> AllStudentResults { get; private set; } = new();

    // Only students who consented: shareable results.
    public List<StudentResult> StudentResults { get; private set; } = new();

    public int TotalSubmissions { get; private set; }
    public int AllSubmissionsCount { get; private set; }
    public int ConsentedSubmissions { get; private set; }

    /// <summary>Average of consented students only.</summary>
    public decimal? AveragePercentage { get; private set; }

    // Statistics over every submission in the filter, null when there are none.
    public decimal? OverallAverage { get; private set; }
    public decimal? Highest { get; private set; }
    public decimal? Lowest { get; private set; }
    public decimal? Median { get; private set; }

    public List<ClassResults.ClassGroup> ClassGroups { get; private set; } = new();
    public List<(string Key, string Label)> ClassOptions { get; private set; } = new();
    public string? SelectedClassLabel { get; private set; }

    private List<ClassResults.Row> _rows = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Assessment = await _context.Tests.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (Assessment == null) return NotFound();

        var attempts = await _context.TestAttempts
            .AsNoTracking()
            .Where(a => a.TestId == id && a.IsCompleted && a.SubmittedAt != null)
            .OrderBy(a => a.SubmittedAt)
            .Select(a => new
            {
                AttemptId = a.Id,
                a.StudentName,
                a.StudentEmail,
                Score = a.Score ?? 0m,
                MaxScore = a.MaxScore ?? 0m,
                SubmittedAt = a.SubmittedAt!.Value,
                a.ScoreSharingConsent,
                a.StudentClassId,
                ClassName = a.StudentClass != null ? a.StudentClass.Name : null,
                ClassTeacher = a.StudentClass != null ? a.StudentClass.Teacher.FullName : null
            })
            .ToListAsync();

        // Classes of different teachers can share a name, so admins see the teacher too.
        static string? Label(string? cls, string? teacher) => cls is null ? null : $"{cls} · {teacher}";

        _rows = attempts.Select(a => new ClassResults.Row(a.AttemptId, a.StudentName, a.StudentEmail, a.StudentClassId,
            Label(a.ClassName, a.ClassTeacher), null, a.Score, a.MaxScore, a.SubmittedAt, a.ScoreSharingConsent)).ToList();
        AllSubmissionsCount = _rows.Count;
        ClassGroups = ClassResults.Group(_rows);
        ClassOptions = ClassGroups.Select(g => (g.Key, g.Label)).ToList();

        if (!string.IsNullOrEmpty(ClassFilter) && ClassOptions.All(o => o.Key != ClassFilter))
            ClassFilter = null;
        SelectedClassLabel = ClassOptions.FirstOrDefault(o => o.Key == ClassFilter).Label;

        AllStudentResults = ClassResults.Filter(_rows, ClassFilter)
            .Select(r => new StudentResult
            {
                AttemptId = r.AttemptId,
                StudentName = r.StudentName,
                StudentEmail = r.StudentEmail,
                Score = r.Score,
                MaxScore = r.MaxScore,
                Percentage = r.Percentage,
                SubmittedAt = r.SubmittedAt,
                ScoreSharingConsent = r.ScoreSharingConsent,
                ClassName = r.ClassName
            })
            .ToList();
        TotalSubmissions = AllStudentResults.Count;

        StudentResults = AllStudentResults.Where(a => a.ScoreSharingConsent).ToList();
        ConsentedSubmissions = StudentResults.Count;
        AveragePercentage = StudentResults.Count > 0 ? Math.Round(StudentResults.Average(a => a.Percentage), 2) : null;

        var stats = ClassResults.Stats.Of(ClassResults.Filter(_rows, ClassFilter).ToList());
        OverallAverage = stats.Average;
        Highest = stats.Highest;
        Lowest = stats.Lowest;
        Median = stats.Median;
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync(int id)
    {
        var result = await OnGetAsync(id);
        if (result is not PageResult) return result;
        var name = ClassResults.Slug(Assessment!.Title) + ClassResults.FileSuffix(ClassFilter, SelectedClassLabel);
        return File(ClassResults.ToCsv(ClassResults.Filter(_rows, ClassFilter), includeAssessment: false),
            "text/csv; charset=utf-8", $"{name}-results.csv");
    }

    public class StudentResult
    {
        public int AttemptId { get; set; }
        public bool ScoreSharingConsent { get; set; }
        public string StudentName { get; set; } = string.Empty;
        public string StudentEmail { get; set; } = string.Empty;
        public decimal Score { get; set; }
        public decimal MaxScore { get; set; }
        public decimal Percentage { get; set; }
        public DateTime SubmittedAt { get; set; }
        public string? ClassName { get; set; }
    }
}
