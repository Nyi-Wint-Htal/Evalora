using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Evalora.Areas.Teacher.Pages;

[Authorize(Roles = "Teacher")]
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
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(teacherId))
        {
            return;
        }

        var availableAssessments = await _context.Tests
            .AsNoTracking()
            .Where(t => t.IsPublished)
            .Where(t => !_context.TeacherAssessments.Any(ta =>
                ta.TestId == t.Id &&
                ta.TeacherId == teacherId))
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .OrderBy(t => t.Title)
            .ToListAsync();
    }
}