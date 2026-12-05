using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Evalora.Ui;
using Evalora.Services;
using System.Security.Claims;

namespace Evalora.Areas.Admin.Pages.Questions;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly QuestionDeletion _deletion;

    public IndexModel(EvaloraDbContext context, QuestionDeletion deletion)
    {
        _context = context;
        _deletion = deletion;
    }

    /// <summary>Deletes a question when nothing depends on it; otherwise explains why not.</summary>
    public async Task<IActionResult> OnPostDeleteAsync(int id, string? returnUrl)
    {
        var result = await _deletion.DeleteAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "");
        TempData[result.Deleted ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        // Back to the same filtered page of the list.
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl.StartsWith("/Admin/Questions")
            ? LocalRedirect(returnUrl)
            : RedirectToPage();
    }

    public IList<QuestionRow> Questions { get; private set; } = new List<QuestionRow>();

    public const int PageSize = 25;

    // "p", not "page": in Razor Pages "page" is the route value naming the page itself.
    [BindProperty(SupportsGet = true, Name = "p")]
    public int PageNumber { get; set; } = 1;

    public int TotalCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    public int AllCount { get; private set; }

    public sealed record QuestionRow(int Id, string Text, string QuestionType, string Subject, string Level, bool IsActive, DateTime UpdatedAt, int? PassageId = null, string? PassageName = null);

    /// <summary>A filter choice with how many questions it would show, given the other filters.</summary>
    public sealed record Facet(string Value, string Label, int Count, bool IsActive = true);

    public static readonly IReadOnlyList<(string Key, string Label)> Sorts =
    [
        ("updated", "Recently updated"),
        ("oldest", "Oldest first"),
        ("text", "Question text A–Z"),
    ];

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? SubjectId { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? LevelId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? TypeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? StatusFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Sort { get; set; }

    public IReadOnlyList<Facet> SubjectFacets { get; private set; } = [];
    public IReadOnlyList<Facet> LevelFacets { get; private set; } = [];
    public IReadOnlyList<Facet> TypeFacets { get; private set; } = [];
    public IReadOnlyList<Facet> StatusFacets { get; private set; } = [];

    public string? SubjectName => SubjectFacets.FirstOrDefault(f => f.Value == SubjectId?.ToString())?.Label;
    public string? LevelName => LevelFacets.FirstOrDefault(f => f.Value == LevelId?.ToString())?.Label;

    public bool IsFiltered =>
        !string.IsNullOrWhiteSpace(Search) || SubjectId is not null || LevelId is not null ||
        !string.IsNullOrWhiteSpace(TypeFilter) || !string.IsNullOrWhiteSpace(StatusFilter);

    private enum Skip { None, Subject, Level, Type, Status }

    // Every filter except the one being counted, so each option shows how
    // many questions it would leave.
    private IQueryable<Question> Filtered(Skip skip)
    {
        var query = _context.Questions.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(Search))
        {
            // Case-insensitive. Escape LIKE wildcards so they are matched literally.
            var search = Search.Trim()
                .Replace("\\", "\\\\")
                .Replace("%", "\\%")
                .Replace("_", "\\_");
            query = query.Where(q => EF.Functions.ILike(q.Text, $"%{search}%"));
        }
        if (skip != Skip.Subject && SubjectId is int subjectId) query = query.Where(q => q.SubjectId == subjectId);
        if (skip != Skip.Level && LevelId is int levelId) query = query.Where(q => q.LevelId == levelId);
        if (skip != Skip.Type && !string.IsNullOrWhiteSpace(TypeFilter)) query = query.Where(q => q.QuestionType == TypeFilter);
        if (skip != Skip.Status)
        {
            if (StatusFilter == "Active") query = query.Where(q => q.IsActive);
            else if (StatusFilter == "Inactive") query = query.Where(q => !q.IsActive);
        }
        return query;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (FilterMemory.Restore(HttpContext, "ev-question-filters") is { } restore) return LocalRedirect(restore);

        // Ignore values that don't name anything (old bookmarks, edited URLs).
        if (StatusFilter is not (null or "Active" or "Inactive")) StatusFilter = null;
        if (TypeFilter is not null && !UiFormat.QuestionTypes.Contains(TypeFilter)) TypeFilter = null;
        if (Sorts.All(s => s.Key != Sort)) Sort = null;

        var subjects = await _context.Subjects.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name, s.IsActive }).ToListAsync();
        var levels = await _context.Levels.AsNoTracking().OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, l.IsActive }).ToListAsync();
        if (SubjectId is int sid && subjects.All(s => s.Id != sid)) SubjectId = null;
        if (LevelId is int lid && levels.All(l => l.Id != lid)) LevelId = null;

        var bySubject = await Filtered(Skip.Subject).GroupBy(q => q.SubjectId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var byLevel = await Filtered(Skip.Level).GroupBy(q => q.LevelId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var byType = await Filtered(Skip.Type).GroupBy(q => q.QuestionType).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var byStatus = await Filtered(Skip.Status).GroupBy(q => q.IsActive).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

        SubjectFacets = subjects.Select(s => new Facet(s.Id.ToString(), s.Name, bySubject.GetValueOrDefault(s.Id), s.IsActive)).ToList();
        LevelFacets = levels.Select(l => new Facet(l.Id.ToString(), l.Name, byLevel.GetValueOrDefault(l.Id), l.IsActive)).ToList();
        TypeFacets = UiFormat.QuestionTypes.Select(t => new Facet(t, UiFormat.QuestionTypeLabel(t), byType.GetValueOrDefault(t))).ToList();
        StatusFacets = [new("Active", "Active", byStatus.GetValueOrDefault(true)), new("Inactive", "Inactive", byStatus.GetValueOrDefault(false))];

        var query = Filtered(Skip.None);
        AllCount = await _context.Questions.CountAsync();
        TotalCount = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);

        query = Sort switch
        {
            "oldest" => query.OrderBy(q => q.UpdatedAt).ThenBy(q => q.Id),
            "text" => query.OrderBy(q => q.Text).ThenBy(q => q.Id),
            _ => query.OrderByDescending(q => q.UpdatedAt).ThenByDescending(q => q.Id),
        };

        // Projected page of rows: names come from joins, no per-row lookups.
        Questions = await query
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .Select(q => new QuestionRow(
                q.Id, q.Text, q.QuestionType, q.Subject.Name, q.Level.Name,
                q.IsActive, q.UpdatedAt, q.PassageId,
                q.Passage == null ? null : (q.Passage.Title ?? q.Passage.Text.Substring(0, Math.Min(60, q.Passage.Text.Length)))))
            .ToListAsync();
        return Page();
    }

    /// <summary>Current filters as route values, with optional overrides (null removes one).</summary>
    public Dictionary<string, string?> RouteWith(string? key = null, string? value = null, int? page = null)
    {
        var route = new Dictionary<string, string?>
        {
            ["Search"] = string.IsNullOrWhiteSpace(Search) ? null : Search,
            ["SubjectId"] = SubjectId?.ToString(),
            ["LevelId"] = LevelId?.ToString(),
            ["TypeFilter"] = TypeFilter,
            ["StatusFilter"] = StatusFilter,
            ["Sort"] = Sort,
        };
        if (key is not null) route[key] = value;
        route[FilterMemory.Marker] = "1";
        if (page is int n && n > 1) route["p"] = n.ToString();
        foreach (var k in route.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) route.Remove(k);
        return route;
    }
}
