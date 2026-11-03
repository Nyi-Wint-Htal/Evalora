using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Pages.Assessments;

public class Results : PageModel
{
    private readonly EvaloraDbContext _context;

    public Results(EvaloraDbContext context)
    {
        _context = context;
    }

    public Test? Assessment { get; private set; }

    public string StudentName { get; private set; } = string.Empty;

    public DateTime? SubmittedAt { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        Guid publicId,
        int attemptId)
    {
        var attempt = await _context.TestAttempts
            .AsNoTracking()
            .Include(a => a.Test)
            .Include(a => a.TeacherAssessment)
            .FirstOrDefaultAsync(a =>
                a.Id == attemptId &&
                a.TeacherAssessment != null &&
                a.TeacherAssessment.PublicId == publicId &&
                a.Test.IsPublished);

        if (attempt == null)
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

        return Page();
    }
}