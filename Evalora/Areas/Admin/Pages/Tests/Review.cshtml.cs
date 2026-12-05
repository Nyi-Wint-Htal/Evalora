using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Evalora.Services.Accounts;
using Evalora.Services;

namespace Evalora.Areas.Admin.Pages.Tests;

// Assessment authoring (create, configure, publish) is Admin-only.
[Authorize(Roles = "Admin")]
public class Review : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly AccountEmails _emails;
    private readonly ILogger<Review> _logger;
    private readonly QuestionDraw _draw;
    private readonly AssessmentLifecycle _lifecycle;

    public Review(EvaloraDbContext context, AccountEmails emails, ILogger<Review> logger, QuestionDraw draw, AssessmentLifecycle lifecycle)
    {
        _draw = draw;
        _lifecycle = lifecycle;
        _context = context;
        _emails = emails;
        _logger = logger;
    }

    public Test? Test { get; private set; }

    public TestVersion? Version { get; private set; }

    public List<TestFormatRule> FormatRules { get; private set; } = new();

    public Dictionary<string, int> AvailableCounts { get; private set; } = new();

    /// <summary>Questions and marks per student (a range when passages differ in size).</summary>
    public QuestionDraw.Totals Totals { get; private set; } = new(0, 0, 0, 0);

    public bool HasRules => FormatRules.Count > 0;

    public bool HasEnoughQuestions =>
        HasRules && FormatRules.All(r =>
            AvailableCounts.GetValueOrDefault(r.QuestionType) >= r.QuestionCount);

    public async Task<IActionResult> OnGetAsync(int id)
    {
        await LoadReviewDataAsync(id);

        if (Test == null)
        {
            return NotFound();
        }

        return Page();
    }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private IActionResult Done(AssessmentLifecycle.Result r, int id, string? page = null)
    {
        TempData[r.Ok ? "SuccessMessage" : "ErrorMessage"] = r.Message;
        return RedirectToPage(page ?? "./Review", new { id = r.Ok && r.Id is int newId ? newId : id });
    }

    public async Task<IActionResult> OnPostUnpublishAsync(int id) => Done(await _lifecycle.UnpublishAsync(id, ActorId), id);

    public async Task<IActionResult> OnPostArchiveAsync(int id) => Done(await _lifecycle.ArchiveAsync(id, ActorId), id);

    public async Task<IActionResult> OnPostRestoreAsync(int id) => Done(await _lifecycle.RestoreAsync(id, ActorId), id);

    public async Task<IActionResult> OnPostDuplicateAsync(int id)
    {
        var r = await _lifecycle.DuplicateAsync(id, ActorId);
        return Done(r, id, r.Ok ? "./Configure" : null);
    }

    public async Task<IActionResult> OnPostPublishAsync(int id)
{
    var test = await LoadTestAsync(id);

    if (test == null)
        return NotFound();

    if (test.IsPublished)
    {
        TempData["ErrorMessage"] =
            "This assessment has already been published.";

        return RedirectToPage("./Review", new { id });
    }

    if (test.IsArchived)
    {
        TempData["ErrorMessage"] = "Restore the assessment from the archive before publishing it.";
        return RedirectToPage("./Review", new { id });
    }

    var version = await _context.TestVersions
        .Where(v => v.TestId == test.Id)
        .OrderByDescending(v => v.VersionNumber)
        .FirstOrDefaultAsync();

    if (version == null)
    {
        TempData["ErrorMessage"] =
            "Configure the assessment before publishing it.";

        return RedirectToPage("./Review", new { id });
    }

    var rules = await _context.TestFormatRules
        .Where(r => r.TestId == test.Id &&
                    r.TestVersionId == version.Id)
        .ToListAsync();

    if (rules.Count == 0 ||
        rules.Any(r => r.QuestionCount <= 0 ||
                       r.MarksPerQuestion <= 0))
    {
        TempData["ErrorMessage"] =
            "Configure a valid question count and marks for every question type.";

        return RedirectToPage("./Review", new { id });
    }

    // Validate the available question pool without copying questions.
    var available = await AvailabilityAsync(test.SubjectId, test.LevelId);
    foreach (var rule in rules)
    {
        var availableCount = available.GetValueOrDefault(rule.QuestionType);

        if (availableCount < rule.QuestionCount)
        {
            TempData["ErrorMessage"] =
                $"Not enough {(rule.QuestionType == QuestionDraw.PassageRule ? "reading passages" : $"active {UiFormatLabel(rule.QuestionType)} questions")}. " +
                $"Required: {rule.QuestionCount}; available: {availableCount}.";

            return RedirectToPage("./Review", new { id });
        }
    }

    // Publish the format only. Individual questions will be selected
    // and snapshotted when each student starts an attempt.
    // Teachers are told about new assessments only, not when one is published again.
    var firstPublish = version.VersionNumber == 1 && !await _context.TeacherAssessments.AnyAsync(ta => ta.TestId == test.Id);
    test.IsPublished = true;
    test.UpdatedAt = DateTime.UtcNow;
    version.PublishedAt = DateTime.UtcNow;

    await _context.SaveChangesAsync();

    if (firstPublish && _emails.CanSend)
    {
        await NotifyTeachersAsync(test.Title);
    }

    TempData["SuccessMessage"] =
        "Assessment format published successfully. " +
        "Questions will be randomly selected for each student.";

    return RedirectToPage("./Review", new { id });
}
    // Tells active teachers who opted in that a new assessment is in the library.
    private async Task NotifyTeachersAsync(string title)
    {
        var teacherRoleId = await _context.Roles.Where(r => r.Name == Roles.Teacher).Select(r => r.Id).FirstOrDefaultAsync();
        var adminRoleId = await _context.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id).FirstOrDefaultAsync();
        var teachers = await _context.Users
            .Where(u => u.IsActive && u.NotifyAssessmentEmails && u.PasswordHash != null &&
                        _context.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == teacherRoleId) &&
                        !_context.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == adminRoleId))
            .ToListAsync();
        var failed = 0;
        foreach (var teacher in teachers)
        {
            if (!await _emails.NotifyAssessmentPublishedAsync(teacher, title)) failed++;
        }
        if (failed > 0) _logger.LogWarning("{Failed} of {Total} assessment emails could not be sent.", failed, teachers.Count);
    }

    private async Task LoadReviewDataAsync(int id)
    {
        Test = await LoadTestAsync(id);

        if (Test == null)
        {
            return;
        }

        Version = await _context.TestVersions
            .AsNoTracking()
            .Where(v => v.TestId == Test.Id)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();

        if (Version == null)
        {
            return;
        }

        FormatRules = await _context.TestFormatRules
            .AsNoTracking()
            .Where(r =>
                r.TestId == Test.Id &&
                r.TestVersionId == Version.Id)
            .OrderBy(r => r.QuestionType)
            .ToListAsync();

        AvailableCounts = await AvailabilityAsync(Test.SubjectId, Test.LevelId);
        Totals = await _draw.TotalsAsync(Test.SubjectId, Test.LevelId, FormatRules);
    }

    /// <summary>Standalone questions per format, plus usable reading passages.</summary>
    private async Task<Dictionary<string, int>> AvailabilityAsync(int subjectId, int levelId)
    {
        var counts = await _draw.StandaloneCountsAsync(subjectId, levelId);
        counts[QuestionDraw.PassageRule] = (await _draw.PassageStatsAsync(subjectId, levelId)).Count;
        return counts;
    }

    private static string UiFormatLabel(string type) => Evalora.Ui.UiFormat.QuestionTypeLabel(type);
    
    private async Task<Test?> LoadTestAsync(int id)
    {
        var query = _context.Tests
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .Where(t => t.Id == id);

        if (User.IsInRole("Teacher") && !User.IsInRole("Admin"))
        {
            var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(teacherId))
            {
                return null;
            }

            query = query.Where(t => t.CreatedByUserId == teacherId);
        }

        return await query.FirstOrDefaultAsync();
    }
}