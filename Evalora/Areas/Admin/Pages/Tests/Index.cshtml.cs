using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Tests;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly AssessmentLifecycle _lifecycle;

    public IndexModel(EvaloraDbContext context, AssessmentLifecycle lifecycle)
    {
        _context = context;
        _lifecycle = lifecycle;
    }

    /// <summary>Show archived assessments instead of the current ones.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Archived { get; set; }

    public int ArchivedCount { get; private set; }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    private IActionResult Done(AssessmentLifecycle.Result r, bool archivedView = false)
    {
        TempData[r.Ok ? "SuccessMessage" : "ErrorMessage"] = r.Message;
        return archivedView ? RedirectToPage(new { archived = true }) : RedirectToPage();
    }

    public async Task<IActionResult> OnPostDuplicateAsync(int id)
    {
        var r = await _lifecycle.DuplicateAsync(id, ActorId);
        if (!r.Ok) return Done(r);
        TempData["SuccessMessage"] = r.Message;
        return RedirectToPage("./Configure", new { id = r.Id });
    }

    public async Task<IActionResult> OnPostArchiveAsync(int id) => Done(await _lifecycle.ArchiveAsync(id, ActorId));

    public async Task<IActionResult> OnPostRestoreAsync(int id) => Done(await _lifecycle.RestoreAsync(id, ActorId), archivedView: true);

    public IList<TestRow> Tests { get; private set; } = new List<TestRow>();

    // One projected query: each row carries its related counts as
    // correlated sub-queries, so there are no per-row lookups.
    public async Task OnGetAsync()
    {
        ArchivedCount = await _context.Tests.CountAsync(t => t.IsArchived);
        Tests = await _context.Tests
            .AsNoTracking()
            .Where(t => t.IsArchived == Archived)
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.Id)
            .Select(t => new TestRow(
                t.Id,
                t.Title,
                t.Subject.Name,
                t.Level.Name,
                t.IsPublished,
                t.TimeLimitMinutes,
                t.UpdatedAt,
                // Questions each student receives, from the latest version's format rules.
                t.Versions.OrderByDescending(v => v.VersionNumber)
                    .Select(v => v.FormatRules.Where(r => r.QuestionType != Evalora.Services.QuestionDraw.PassageRule).Sum(r => r.QuestionCount))
                    .FirstOrDefault(),
                t.Versions.OrderByDescending(v => v.VersionNumber)
                    .Select(v => v.FormatRules.Where(r => r.QuestionType == Evalora.Services.QuestionDraw.PassageRule).Sum(r => r.QuestionCount))
                    .FirstOrDefault(),
                t.TestQuestions.Count(),
                t.Versions.Count(),
                t.TestAttempts.Count(a => a.IsCompleted),
                t.TeacherAssessments.Count(),
                t.TestAttempts.Count(),
                t.IsArchived))
            .ToListAsync();
    }

    public sealed record TestRow(
        int Id, string Title, string Subject, string Level, bool IsPublished, int? TimeLimitMinutes,
        DateTime UpdatedAt, int QuestionCount, int PassageCount, int LinkedQuestionCount, int VersionCount, int SubmissionCount, int TeacherLinkCount,
        int AttemptCount = 0, bool IsArchived = false)
    {
        /// <summary>Never used by teachers or students (a configured draft can still go).</summary>
        public bool CanDelete => !IsPublished && AttemptCount == 0 && TeacherLinkCount == 0 && LinkedQuestionCount == 0;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id) => Done(await _lifecycle.DeleteAsync(id, ActorId), Archived);
}