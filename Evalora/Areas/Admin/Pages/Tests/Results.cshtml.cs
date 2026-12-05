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

    /// <summary>Teacher filter: empty = all teachers, or a teacher's user id.</summary>
    [BindProperty(SupportsGet = true, Name = "teacher")]
    public string? TeacherFilter { get; set; }

    // Submitted attempts in the current filters.
    /// <summary>Short answers still to be marked, per attempt.</summary>
    public Dictionary<int, int> ToMark { get; private set; } = new();

    public List<StudentResult> AllStudentResults { get; private set; } = new();

    public int TotalSubmissions { get; private set; }
    public int AllSubmissionsCount { get; private set; }

    // Statistics over every submission in the filter, null when there are none.
    public decimal? OverallAverage { get; private set; }
    public decimal? Highest { get; private set; }
    public decimal? Lowest { get; private set; }
    public decimal? Median { get; private set; }

    /// <summary>Per-class statistics within the teacher filter, including classes without submissions.</summary>
    public List<ClassResults.ClassGroup> ClassGroups { get; private set; } = new();
    public List<(string Key, string Label)> ClassOptions { get; private set; } = new();
    public List<(string Id, string Name)> TeacherOptions { get; private set; } = new();
    public string? SelectedClassLabel { get; private set; }
    public string? SelectedTeacherName { get; private set; }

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
                a.StudentClassId,
                TeacherId = a.StudentClass != null ? a.StudentClass.TeacherId
                    : a.TeacherAssessment != null ? a.TeacherAssessment.TeacherId : null,
                ClassName = a.StudentClass != null ? a.StudentClass.Name : null,
                ClassTeacher = a.StudentClass != null ? a.StudentClass.Teacher!.FullName : null
            })
            .ToListAsync();

        // Teachers who issued a link for this assessment or have submissions in it.
        var linkTeachers = await _context.TeacherAssessments.AsNoTracking()
            .Where(l => l.TestId == id).Select(l => l.TeacherId).ToListAsync();
        var teacherIds = linkTeachers.Concat(attempts.Select(a => a.TeacherId).OfType<string>()).ToHashSet();
        TeacherOptions = (await _context.Users.AsNoTracking()
                .Where(u => teacherIds.Contains(u.Id))
                .Select(u => new { u.Id, u.FullName })
                .ToListAsync())
            .OrderBy(u => u.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(u => (u.Id, u.FullName))
            .ToList();
        if (!string.IsNullOrEmpty(TeacherFilter) && TeacherOptions.All(t => t.Id != TeacherFilter))
            TeacherFilter = null;
        SelectedTeacherName = TeacherOptions.FirstOrDefault(t => t.Id == TeacherFilter).Name;

        // Classes of the teachers in the filter, so a class shows up before its first submission.
        var scopeTeachers = TeacherFilter is null ? teacherIds : new HashSet<string> { TeacherFilter };
        var classes = await _context.StudentClasses.AsNoTracking()
            .Where(c => scopeTeachers.Contains(c.TeacherId))
            .Select(c => new { c.Id, c.Name, Teacher = c.Teacher!.FullName })
            .ToListAsync();

        // Classes of different teachers can share a name, so admins see the teacher too.
        static string Label(string cls, string? teacher) => $"{cls} · {teacher}";

        var inScope = attempts.Where(a => TeacherFilter is null || a.TeacherId == TeacherFilter).ToList();
        _rows = inScope.Select(a => new ClassResults.Row(a.AttemptId, a.StudentName, a.StudentEmail, a.StudentClassId,
            a.ClassName is null ? null : Label(a.ClassName, a.ClassTeacher), null, a.Score, a.MaxScore, a.SubmittedAt)).ToList();
        AllSubmissionsCount = _rows.Count;

        var withResults = ClassResults.Group(_rows);
        var empty = classes.Where(c => withResults.All(g => g.Key != c.Id.ToString()))
            .Select(c => new ClassResults.ClassGroup(c.Id.ToString(), Label(c.Name, c.Teacher), false, ClassResults.Stats.Of([])));
        ClassGroups = withResults.Concat(empty)
            .OrderBy(g => g.IsUnassigned).ThenBy(g => g.Stats.Count == 0).ThenBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        ClassOptions = ClassGroups
            .OrderBy(g => g.IsUnassigned).ThenBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.Key, g.Label)).ToList();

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
                ClassName = r.ClassName
            })
            .ToList();
        TotalSubmissions = AllStudentResults.Count;
        ToMark = await ShortAnswerMarking.UnmarkedByAttemptAsync(_context, AllStudentResults.Select(r => r.AttemptId).ToList());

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
        var name = ClassResults.Slug(Assessment!.Title)
                   + (ClassFilter is null && SelectedTeacherName is not null ? "-" + ClassResults.Slug(SelectedTeacherName) : "")
                   + ClassResults.FileSuffix(ClassFilter, SelectedClassLabel);
        return File(ClassResults.ToCsv(ClassResults.Filter(_rows, ClassFilter), includeAssessment: false),
            "text/csv; charset=utf-8", $"{name}-results.csv");
    }

    public class StudentResult
    {
        public int AttemptId { get; set; }
        public string StudentName { get; set; } = string.Empty;
        public string StudentEmail { get; set; } = string.Empty;
        public decimal Score { get; set; }
        public decimal MaxScore { get; set; }
        public decimal Percentage { get; set; }
        public DateTime SubmittedAt { get; set; }
        public string? ClassName { get; set; }
    }
}
