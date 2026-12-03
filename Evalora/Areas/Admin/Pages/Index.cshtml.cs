using Evalora.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public IndexModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public int SubjectCount { get; private set; }
    public int LevelCount { get; private set; }
    public int QuestionCount { get; private set; }
    public int TestCount { get; private set; }

    public async Task OnGetAsync()
    {
        SubjectCount = await _context.Subjects.CountAsync();
        LevelCount = await _context.Levels.CountAsync();
        QuestionCount = await _context.Questions.CountAsync();
        TestCount = await _context.Tests.CountAsync();
    }
}