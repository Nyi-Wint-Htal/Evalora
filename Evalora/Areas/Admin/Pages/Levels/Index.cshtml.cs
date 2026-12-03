using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Levels;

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

    public List<Level> Levels { get; private set; } = new();

    [BindProperty]
    public LevelInput Input { get; set; } = new();

    public class LevelInput
    {
        [System.ComponentModel.DataAnnotations.Required(
            ErrorMessage = "Level name is required.")]
        [System.ComponentModel.DataAnnotations.StringLength(
            100,
            ErrorMessage = "Level name cannot exceed 100 characters.")]
        public string Name { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.StringLength(
            500,
            ErrorMessage = "Description cannot exceed 500 characters.")]
        public string? Description { get; set; }
    }

    public async Task OnGetAsync()
    {
        await LoadLevelsAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!ModelState.IsValid)
        {
            await LoadLevelsAsync();
            return Page();
        }

        var name = Input.Name.Trim();

        var duplicateExists = await _context.Levels
            .AnyAsync(l => l.Name.ToLower() == name.ToLower());

        if (duplicateExists)
        {
            ModelState.AddModelError(
                "Input.Name",
                "A level with this name already exists.");

            await LoadLevelsAsync();
            return Page();
        }

        var level = new Level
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
            _context.Levels.Add(level);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                $"Level '{level.Name}' was created successfully.";

            return RedirectToPage();
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Failed to create a level.");

            ModelState.AddModelError(
                string.Empty,
                "The level could not be created. Please check whether its name already exists.");

            await LoadLevelsAsync();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(int id)
    {
        var level = await _context.Levels
            .FirstOrDefaultAsync(l => l.Id == id);

        if (level is null)
        {
            TempData["ErrorMessage"] = "The level could not be found.";
            return RedirectToPage();
        }

        level.IsActive = !level.IsActive;

        try
        {
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                $"Level '{level.Name}' is now " +
                $"{(level.IsActive ? "active" : "inactive")}.";
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(
                ex,
                "Failed to change status for level {LevelId}.",
                id);

            TempData["ErrorMessage"] =
                "The level status could not be updated.";
        }

        return RedirectToPage();
    }

    private async Task LoadLevelsAsync()
    {
        Levels = await _context.Levels
            .AsNoTracking()
            .OrderBy(l => l.Name)
            .ToListAsync();
    }
}