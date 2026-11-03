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

    public async Task OnGetAsync()
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return;
        }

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
}