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

    public IList<QuestionRow> Questions { get; private set; } = new List<QuestionRow>();

    public const int PageSize = 25;

    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageNumber { get; set; } = 1;

    public int TotalCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    public int AllCount { get; private set; }

    public sealed record QuestionRow(int Id, string Text, string QuestionType, string Subject, string Level, bool IsActive, DateTime UpdatedAt);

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

        AllCount = await _context.Questions.CountAsync();
        TotalCount = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);

        // Projected page of rows: names come from joins, no per-row lookups.
        Questions = await query
            .OrderByDescending(q => q.UpdatedAt)
            .ThenByDescending(q => q.Id)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .Select(q => new QuestionRow(
                q.Id, q.Text, q.QuestionType, q.Subject.Name, q.Level.Name,
                q.IsActive, q.UpdatedAt))
            .ToListAsync();
    }
}