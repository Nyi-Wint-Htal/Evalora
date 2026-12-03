using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Subjects;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly ILogger<IndexModel> _logger;

    public IndexModel(
        EvaloraDbContext context,
        ILogger<IndexModel> logger)
    {
        _context = context;
        _logger = logger;
    }

    public List<Subject> Subjects { get; private set; } = new();

    [BindProperty]
    public SubjectInput Input { get; set; } = new();

    public class SubjectInput
    {
        [System.ComponentModel.DataAnnotations.Required(
            ErrorMessage = "Subject name is required.")]
        [System.ComponentModel.DataAnnotations.StringLength(
            100, ErrorMessage = "Subject name cannot exceed 100 characters.")]
        public string Name { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.StringLength(
            500, ErrorMessage = "Description cannot exceed 500 characters.")]
        public string? Description { get; set; }
    }

    public async Task OnGetAsync()
    {
        await LoadSubjectsAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!ModelState.IsValid)
        {
            await LoadSubjectsAsync();
            return Page();
        }

        var name = Input.Name.Trim();

        var duplicateExists = await _context.Subjects
            .AnyAsync(s => s.Name.ToLower() == name.ToLower());

        if (duplicateExists)
        {
            ModelState.AddModelError(
                "Input.Name",
                "A subject with this name already exists.");

            await LoadSubjectsAsync();
            return Page();
        }

        var subject = new Subject
        {
            Name = name,
            Description = string.IsNullOrWhiteSpace(Input.Description)
                ? null
                : Input.Description.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            _context.Subjects.Add(subject);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                $"Subject '{subject.Name}' was created successfully.";

            return RedirectToPage();
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Failed to create a subject.");

            ModelState.AddModelError(
                string.Empty,
                "The subject could not be created. Please check whether its name already exists.");

            await LoadSubjectsAsync();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(int id)
    {
        var subject = await _context.Subjects
            .FirstOrDefaultAsync(s => s.Id == id);

        if (subject is null)
        {
            TempData["ErrorMessage"] = "The subject could not be found.";
            return RedirectToPage();
        }

        subject.IsActive = !subject.IsActive;

        try
        {
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                $"Subject '{subject.Name}' is now " +
                $"{(subject.IsActive ? "active" : "inactive")}.";
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(
                ex,
                "Failed to change status for subject {SubjectId}.",
                id);

            TempData["ErrorMessage"] =
                "The subject status could not be updated.";
        }

        return RedirectToPage();
    }

    private async Task LoadSubjectsAsync()
    {
        Subjects = await _context.Subjects
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ToListAsync();
    }
}