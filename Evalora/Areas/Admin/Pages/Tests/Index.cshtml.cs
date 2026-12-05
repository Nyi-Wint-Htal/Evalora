using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Tests;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public IndexModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public IList<TestRow> Tests { get; private set; } = new List<TestRow>();

    // One projected query: each row carries its related counts as
    // correlated sub-queries, so there are no per-row lookups.
    public async Task OnGetAsync()
    {
        Tests = await _context.Tests
            .AsNoTracking()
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
                t.TeacherAssessments.Count()))
            .ToListAsync();
    }

    public sealed record TestRow(
        int Id, string Title, string Subject, string Level, bool IsPublished, int? TimeLimitMinutes,
        DateTime UpdatedAt, int QuestionCount, int PassageCount, int LinkedQuestionCount, int VersionCount, int SubmissionCount, int TeacherLinkCount)
    {
        public bool CanDelete => VersionCount == 0 && SubmissionCount == 0 && TeacherLinkCount == 0 && LinkedQuestionCount == 0;
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var test = await _context.Tests
            .FirstOrDefaultAsync(t => t.Id == id);

        if (test == null)
        {
            TempData["ErrorMessage"] = "The assessment could not be found.";
            return RedirectToPage();
        }

        // Protect student results, published versions, and teacher assignments.
        var hasAttempts = await _context.TestAttempts
            .AnyAsync(a => a.TestId == id);

        var hasTeacherAssignments = await _context.TeacherAssessments
            .AnyAsync(a => a.TestId == id);

        var hasVersions = await _context.TestVersions
            .AnyAsync(v => v.TestId == id);

        var hasLinkedQuestions = await _context.TestQuestions
            .AnyAsync(q => q.TestId == id);

        if (hasAttempts || hasTeacherAssignments ||
            hasVersions || hasLinkedQuestions)
        {
            TempData["ErrorMessage"] =
                "This assessment cannot be deleted because it has related " +
                "versions, questions, teacher assignments, or student attempts. " +
                "Existing assessment history has been preserved.";

            return RedirectToPage();
        }

        _context.Tests.Remove(test);

        try
        {
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Assessment deleted successfully.";
        }
        catch (DbUpdateException)
        {
            TempData["ErrorMessage"] =
                "The assessment could not be deleted because related records " +
                "still exist. No related records were intentionally deleted.";
        }

        return RedirectToPage();
    }
}