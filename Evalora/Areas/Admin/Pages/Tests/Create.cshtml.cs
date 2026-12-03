using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Tests;

// Assessment authoring (create, configure, publish) is Admin-only.
[Authorize(Roles = "Admin")]
public class CreateModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public CreateModel(EvaloraDbContext context)
    {
        _context = context;
    }

    [BindProperty]
    public TestInput Input { get; set; } = new();

    public List<SelectListItem> Subjects { get; private set; } = new();

    public List<SelectListItem> Levels { get; private set; } = new();

    public class TestInput
    {
        [Required(ErrorMessage = "Please enter a test title.")]
        [StringLength(200, ErrorMessage = "The title cannot exceed 200 characters.")]
        public string Title { get; set; } = string.Empty;

        [StringLength(2000, ErrorMessage = "The description cannot exceed 2000 characters.")]
        public string? Description { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Please select a subject.")]
        public int SubjectId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Please select a level.")]
        public int LevelId { get; set; }
    }

    public async Task OnGetAsync()
    {
        await LoadDropdownsAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadDropdownsAsync();

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var subjectExists = await _context.Subjects
            .AnyAsync(s => s.Id == Input.SubjectId && s.IsActive);

        var levelExists = await _context.Levels
            .AnyAsync(l => l.Id == Input.LevelId && l.IsActive);

        if (!subjectExists)
        {
            ModelState.AddModelError(
                "Input.SubjectId",
                "Please select an active subject.");
        }

        if (!levelExists)
        {
            ModelState.AddModelError(
                "Input.LevelId",
                "Please select an active level.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var test = new Test
        {
            Title = Input.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(Input.Description)
                ? null
                : Input.Description.Trim(),
            SubjectId = Input.SubjectId,
            LevelId = Input.LevelId,
            CreatedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)
                              ?? throw new InvalidOperationException(
                                  "The current user could not be identified."),
            PublicId = Guid.NewGuid(),
            IsPublished = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.Tests.Add(test);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = "Test created successfully as a draft.";

        if (User.IsInRole("Admin"))
        {
            return RedirectToPage("/Tests/Index", new { area = "Admin" });
        }

        return RedirectToPage("/Index", new { area = "Teacher" });
    }

    private string _contextAccessorUserId()
    {
        return User.FindFirst(
            System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? throw new InvalidOperationException(
                "The current user could not be identified.");
    }

    private async Task LoadDropdownsAsync()
    {
        Subjects = await _context.Subjects
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new SelectListItem
            {
                Value = s.Id.ToString(),
                Text = s.Name
            })
            .ToListAsync();

        Levels = await _context.Levels
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.Name)
            .Select(l => new SelectListItem
            {
                Value = l.Id.ToString(),
                Text = l.Name
            })
            .ToListAsync();
    }
}