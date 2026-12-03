using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Pages.Assessments;

public class Results : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly AttemptAccessService _access;

    public Results(EvaloraDbContext context, AttemptAccessService access)
    {
        _context = context;
        _access = access;
    }

    public Test? Assessment { get; private set; }

    public string StudentName { get; private set; } = string.Empty;

    public DateTime? SubmittedAt { get; private set; }

    // The student's own choice, shown back to them as confirmation.
    public bool ScoreSharingConsent { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        Guid publicId,
        Guid attemptPublicId)
    {
        var attempt = await _context.TestAttempts
            .AsNoTracking()
            .Include(a => a.Test)
            .Include(a => a.TeacherAssessment)
            .FirstOrDefaultAsync(a =>
                a.AttemptPublicId == attemptPublicId &&
                a.TeacherAssessment != null &&
                a.TeacherAssessment.PublicId == publicId &&
                a.Test.IsPublished);

        // Only the browser that took the attempt may view this page.
        if (attempt == null || !_access.HasAccess(Request, attempt))
        {
            return NotFound();
        }

        if (!attempt.IsCompleted || !attempt.SubmittedAt.HasValue)
        {
            return BadRequest("This assessment has not been submitted.");
        }

        Assessment = attempt.Test;
        StudentName = attempt.StudentName;
        SubmittedAt = attempt.SubmittedAt;
        ScoreSharingConsent = attempt.ScoreSharingConsent;

        return Page();
    }
}