using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Questions;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public IndexModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public IList<Question> Questions { get; private set; } = new List<Question>();

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? TypeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? StatusFilter { get; set; }

    public async Task OnGetAsync()
    {
        var query = _context.Questions
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(Search))
        {
            // Case-insensitive, like the previous MySQL behaviour. Escape
            // LIKE wildcards so they are matched literally.
            var search = Search.Trim()
                .Replace("\\", "\\\\")
                .Replace("%", "\\%")
                .Replace("_", "\\_");
            query = query.Where(q => EF.Functions.ILike(q.Text, $"%{search}%"));
        }

        if (!string.IsNullOrWhiteSpace(TypeFilter))
        {
            query = query.Where(q => q.QuestionType == TypeFilter);
        }

        if (StatusFilter == "Active")
        {
            query = query.Where(q => q.IsActive);
        }
        else if (StatusFilter == "Inactive")
        {
            query = query.Where(q => !q.IsActive);
        }

        Questions = await query
            .OrderByDescending(q => q.UpdatedAt)
            .ThenByDescending(q => q.Id)
            .ToListAsync();
    }
}