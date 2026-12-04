using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages;

[Authorize(Roles = "Teacher")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public IndexModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public IList<Test> AvailableAssessments { get; private set; }
        = new List<Test>();

    public IList<TeacherAssessment> MyAssessments { get; private set; }
        = new List<TeacherAssessment>();

    public string TeacherName { get; private set; } = string.Empty;

    /// <summary>Active classes: students need one of their codes to start an assessment.</summary>
    public int ActiveClassCount { get; private set; }

    // Per-link statistics, keyed by TeacherAssessment.Id. Built from one
    // grouped query over TestAttempts restricted to this teacher's links.
    public IReadOnlyDictionary<int, LinkStats> Stats { get; private set; } =
        new Dictionary<int, LinkStats>();

    public IReadOnlyList<RecentSubmission> RecentSubmissions { get; private set; } = [];

    public int TotalSubmissions => Stats.Values.Sum(s => s.Submitted);
    public int TotalInProgress => Stats.Values.Sum(s => s.InProgress);
    public decimal? OverallAverage { get; private set; }

    public sealed record LinkStats(int Submitted, int InProgress, decimal? Average, DateTime? LastSubmittedAt);
    public sealed record RecentSubmission(int LinkId, string StudentName, string TestTitle, DateTime SubmittedAt, decimal? Percentage);

    public async Task OnGetAsync()
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return;
        }

        ActiveClassCount = await _context.StudentClasses.CountAsync(c => c.TeacherId == teacherId && c.IsActive);

        // Official assessments that are published and not yet selected
        // by this teacher.
        AvailableAssessments = await _context.Tests
            .AsNoTracking()
            .Where(t => t.IsPublished)
            .Where(t => !_context.TeacherAssessments.Any(ta =>
                ta.TestId == t.Id &&
                ta.TeacherId == teacherId))
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .OrderBy(t => t.Title)
            .ToListAsync();

        // Assessments selected by this teacher.
        MyAssessments = await _context.TeacherAssessments
            .AsNoTracking()
            .Where(ta => ta.TeacherId == teacherId)
            .Include(ta => ta.Test)
                .ThenInclude(t => t.Subject)
            .Include(ta => ta.Test)
                .ThenInclude(t => t.Level)
            .OrderByDescending(ta => ta.CreatedAt)
            .ToListAsync();

        TeacherName = await _context.Users.AsNoTracking()
            .Where(u => u.Id == teacherId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync() ?? string.Empty;

        var now = DateTime.UtcNow;
        var ownAttempts = _context.TestAttempts.AsNoTracking()
            .Where(a => a.TeacherAssessment != null && a.TeacherAssessment.TeacherId == teacherId);

        Stats = (await ownAttempts
                .GroupBy(a => a.TeacherAssessmentId!.Value)
                .Select(g => new
                {
                    LinkId = g.Key,
                    Submitted = g.Count(a => a.IsCompleted),
                    InProgress = g.Count(a => !a.IsCompleted && (a.DeadlineAt == null || a.DeadlineAt > now)),
                    Average = g.Where(a => a.IsCompleted && a.Score != null && a.MaxScore != null && a.MaxScore > 0)
                        .Average(a => (decimal?)(a.Score!.Value * 100m / a.MaxScore!.Value)),
                    Last = g.Max(a => a.SubmittedAt)
                })
                .ToListAsync())
            .ToDictionary(x => x.LinkId, x => new LinkStats(x.Submitted, x.InProgress, x.Average, x.Last));

        OverallAverage = await ownAttempts
            .Where(a => a.IsCompleted && a.Score != null && a.MaxScore != null && a.MaxScore > 0)
            .Select(a => (decimal?)(a.Score!.Value * 100m / a.MaxScore!.Value))
            .AverageAsync();

        RecentSubmissions = await ownAttempts
            .Where(a => a.IsCompleted && a.SubmittedAt != null)
            .OrderByDescending(a => a.SubmittedAt)
            .Take(6)
            .Select(a => new RecentSubmission(
                a.TeacherAssessmentId!.Value,
                a.StudentName,
                a.Test.Title,
                a.SubmittedAt!.Value,
                a.Score != null && a.MaxScore != null && a.MaxScore > 0 ? a.Score.Value * 100m / a.MaxScore.Value : null))
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostUseAssessmentAsync(int testId)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Forbid();
        }

        // Only published official assessments can be selected.
        var test = await _context.Tests
            .AsNoTracking()
            .FirstOrDefaultAsync(t =>
                t.Id == testId &&
                t.IsPublished);

        if (test == null)
        {
            return NotFound();
        }

        // Prevent duplicate selections, including repeated form posts.
        var alreadySelected = await _context.TeacherAssessments
            .AnyAsync(ta =>
                ta.TestId == testId &&
                ta.TeacherId == teacherId);

        if (!alreadySelected)
        {
            var teacherAssessment = new TeacherAssessment
            {
                TestId = testId,
                TeacherId = teacherId,
                PublicId = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow
            };

            _context.TeacherAssessments.Add(teacherAssessment);

            try
            {
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] =
                    $"“{test.Title}” is in your workspace. Copy its student link to share it.";
            }
            catch (DbUpdateException)
            {
                // The unique database constraint is the final safeguard
                // against two requests selecting the same assessment.
                // Re-load the dashboard instead of exposing database details.
                _context.ChangeTracker.Clear();
            }
        }

        return RedirectToPage("/Index");
    }

    // Opens or closes this teacher's student link.
    public async Task<IActionResult> OnPostSetLinkOpenAsync(int id, bool isOpen)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Forbid();
        }

        var updated = await _context.TeacherAssessments
            .Where(ta => ta.Id == id && ta.TeacherId == teacherId)
            .ExecuteUpdateAsync(setters =>
                setters.SetProperty(ta => ta.IsOpen, isOpen));

        if (updated == 0)
        {
            return NotFound();
        }

        TempData["SuccessMessage"] = isOpen
            ? "The student link is open again."
            : "The student link is closed. Students can no longer start or resume attempts.";

        return RedirectToPage("/Index");
    }
}
