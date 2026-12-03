using Evalora.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages;

// Admin "Command Center". Every figure on the page comes from the database
// through read-only, projected queries (AsNoTracking, no entity graphs, no
// per-row lookups). Nothing is written.
[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private const int TrendDays = 14;
    private readonly EvaloraDbContext _context;

    public IndexModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public string AdminName { get; private set; } = string.Empty;

    // Content totals (Subjects, Levels, Questions, Tests tables).
    public int SubjectCount { get; private set; }
    public int LevelCount { get; private set; }
    public int QuestionCount { get; private set; }
    public int ActiveQuestionCount { get; private set; }
    public int TestCount { get; private set; }
    public int PublishedTestCount { get; private set; }
    public int TeacherCount { get; private set; }
    public int OpenLinkCount { get; private set; }

    // Attempt totals (TestAttempts table).
    public int SubmissionCount { get; private set; }
    public int InProgressCount { get; private set; }
    public decimal? AveragePercentage { get; private set; }

    public IReadOnlyList<TypeCount> QuestionsByType { get; private set; } = [];
    public IReadOnlyList<DayCount> SubmissionTrend { get; private set; } = [];
    public IReadOnlyList<AssessmentStat> TopAssessments { get; private set; } = [];
    public IReadOnlyList<RecentSubmission> RecentSubmissions { get; private set; } = [];
    public IReadOnlyList<ActivityItem> RecentActivity { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var now = DateTime.UtcNow;
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        AdminName = await _context.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync() ?? string.Empty;

        SubjectCount = await _context.Subjects.CountAsync();
        LevelCount = await _context.Levels.CountAsync();
        QuestionCount = await _context.Questions.CountAsync();
        ActiveQuestionCount = await _context.Questions.CountAsync(q => q.IsActive);
        TestCount = await _context.Tests.CountAsync();
        PublishedTestCount = await _context.Tests.CountAsync(t => t.IsPublished);
        OpenLinkCount = await _context.TeacherAssessments.CountAsync(a => a.IsOpen);

        // Users holding the Teacher role (AspNetUserRoles joined to AspNetRoles).
        TeacherCount = await _context.UserRoles
            .Join(_context.Roles.Where(r => r.Name == "Teacher"), ur => ur.RoleId, r => r.Id, (ur, r) => ur.UserId)
            .Distinct()
            .CountAsync();

        SubmissionCount = await _context.TestAttempts.CountAsync(a => a.IsCompleted);
        InProgressCount = await _context.TestAttempts
            .CountAsync(a => !a.IsCompleted && (a.DeadlineAt == null || a.DeadlineAt > now));

        // Average percentage over scored submissions only; null when there are none.
        AveragePercentage = await _context.TestAttempts
            .Where(a => a.IsCompleted && a.Score != null && a.MaxScore != null && a.MaxScore > 0)
            .Select(a => (decimal?)(a.Score!.Value * 100m / a.MaxScore!.Value))
            .AverageAsync();

        QuestionsByType = (await _context.Questions.AsNoTracking()
                .GroupBy(q => q.QuestionType)
                .Select(g => new { Type = g.Key, Count = g.Count() })
                .OrderByDescending(t => t.Count)
                .ToListAsync())
            .Select(t => new TypeCount(t.Type, t.Count))
            .ToList();

        // Submissions per local day for the last 14 days. Only timestamps are
        // loaded; grouping by the server's local date happens in memory.
        var since = now.Date.AddDays(-(TrendDays + 1));
        var stamps = await _context.TestAttempts.AsNoTracking()
            .Where(a => a.IsCompleted && a.SubmittedAt != null && a.SubmittedAt >= since)
            .Select(a => a.SubmittedAt!.Value)
            .ToListAsync();
        var today = DateTime.SpecifyKind(now, DateTimeKind.Utc).ToLocalTime().Date;
        var byDay = stamps
            .GroupBy(s => DateTime.SpecifyKind(s, DateTimeKind.Utc).ToLocalTime().Date)
            .ToDictionary(g => g.Key, g => g.Count());
        SubmissionTrend = Enumerable.Range(0, TrendDays)
            .Select(i => today.AddDays(i - TrendDays + 1))
            .Select(d => new DayCount(d, byDay.GetValueOrDefault(d)))
            .ToList();

        // Assessments with the most submissions, with their average percentage.
        var top = await _context.TestAttempts.AsNoTracking()
            .Where(a => a.IsCompleted)
            .GroupBy(a => a.TestId)
            .Select(g => new
            {
                TestId = g.Key,
                Count = g.Count(),
                Average = g.Where(a => a.Score != null && a.MaxScore != null && a.MaxScore > 0)
                    .Average(a => (decimal?)(a.Score!.Value * 100m / a.MaxScore!.Value))
            })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync();
        var topIds = top.Select(t => t.TestId).ToList();
        var titles = await _context.Tests.AsNoTracking()
            .Where(t => topIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Title, Subject = t.Subject.Name, Level = t.Level.Name })
            .ToDictionaryAsync(t => t.Id);
        TopAssessments = top
            .Where(t => titles.ContainsKey(t.TestId))
            .Select(t => new AssessmentStat(t.TestId, titles[t.TestId].Title,
                $"{titles[t.TestId].Subject} · {titles[t.TestId].Level}", t.Count, t.Average))
            .ToList();

        RecentSubmissions = await _context.TestAttempts.AsNoTracking()
            .Where(a => a.IsCompleted && a.SubmittedAt != null)
            .OrderByDescending(a => a.SubmittedAt)
            .Take(6)
            .Select(a => new RecentSubmission(
                a.TestId,
                a.StudentName,
                a.Test.Title,
                a.TeacherAssessment != null ? a.TeacherAssessment.Teacher.FullName : null,
                a.SubmittedAt!.Value,
                a.Score != null && a.MaxScore != null && a.MaxScore > 0
                    ? a.Score.Value * 100m / a.MaxScore.Value
                    : null))
            .ToListAsync();

        // Recent content changes: assessments and questions, newest first.
        var testActivity = await _context.Tests.AsNoTracking()
            .OrderByDescending(t => t.UpdatedAt)
            .Take(5)
            .Select(t => new ActivityItem("assessment", t.Id, t.Title, t.IsPublished, t.CreatedAt, t.UpdatedAt))
            .ToListAsync();
        var questionActivity = await _context.Questions.AsNoTracking()
            .OrderByDescending(q => q.UpdatedAt)
            .Take(5)
            .Select(q => new ActivityItem("question", q.Id, q.Text, q.IsActive, q.CreatedAt, q.UpdatedAt))
            .ToListAsync();
        RecentActivity = testActivity.Concat(questionActivity)
            .OrderByDescending(a => a.UpdatedAt)
            .Take(6)
            .ToList();
    }

    public sealed record TypeCount(string Type, int Count);
    public sealed record DayCount(DateTime Day, int Count);
    public sealed record AssessmentStat(int TestId, string Title, string Meta, int Submissions, decimal? Average);
    public sealed record RecentSubmission(int TestId, string StudentName, string TestTitle, string? TeacherName, DateTime SubmittedAt, decimal? Percentage);
    public sealed record ActivityItem(string Kind, int Id, string Title, bool Flag, DateTime CreatedAt, DateTime UpdatedAt);
}
