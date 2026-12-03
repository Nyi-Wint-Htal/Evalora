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

    public IList<Test> Tests { get; private set; } = new List<Test>();

    public async Task OnGetAsync()
    {
        Tests = await _context.Tests
            .AsNoTracking()
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync();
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