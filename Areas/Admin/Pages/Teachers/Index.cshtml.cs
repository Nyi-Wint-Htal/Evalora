using Evalora.Data;
using Microsoft.EntityFrameworkCore;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
namespace Evalora.Areas.Admin.Pages.Teachers;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<IndexModel> _logger;

    public IndexModel(
        EvaloraDbContext context,
        UserManager<ApplicationUser> userManager,
        ILogger<IndexModel> logger)
    {
        _context = context;
        _userManager = userManager;
        _logger = logger;
    }

    public List<TeacherViewModel> Teachers { get; private set; } = new();

    public class TeacherViewModel
    {
        public string Id { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    public async Task OnGetAsync()
    {
        await LoadTeachersAsync();
    }

    public async Task<IActionResult> OnPostDeactivateAsync(string id)
    {
        var teacher = await _userManager.FindByIdAsync(id);

        if (teacher is null ||
            !await _userManager.IsInRoleAsync(teacher, "Teacher") ||
            await _userManager.IsInRoleAsync(teacher, "Admin"))
        {
            TempData["ErrorMessage"] =
                "The requested teacher account could not be found or cannot be changed.";

            return RedirectToPage();
        }

        if (!teacher.IsActive)
        {
            TempData["ErrorMessage"] = "This teacher account is already inactive.";
            return RedirectToPage();
        }

        teacher.IsActive = false;

        var result = await _userManager.UpdateAsync(teacher);

        if (!result.Succeeded)
        {
            _logger.LogError(
                "Failed to deactivate teacher account {UserId}.",
                teacher.Id);

            TempData["ErrorMessage"] =
                "The account could not be deactivated. Please try again.";
            
            return RedirectToPage();
        }

        TempData["SuccessMessage"] =
            $"The account for {teacher.FullName} has been deactivated.";

        return RedirectToPage();
    }
    
    

    public async Task<IActionResult> OnPostReactivateAsync(string id)
    {
        var teacher = await _userManager.FindByIdAsync(id);

        if (teacher is null ||
            !await _userManager.IsInRoleAsync(teacher, "Teacher") ||
            await _userManager.IsInRoleAsync(teacher, "Admin"))
        {
            TempData["ErrorMessage"] =
                "The requested teacher account could not be found or cannot be changed.";

            return RedirectToPage();
        }

        if (teacher.IsActive)
        {
            TempData["ErrorMessage"] = "This teacher account is already active.";
            return RedirectToPage();
        }

        teacher.IsActive = true;

        var result = await _userManager.UpdateAsync(teacher);

        if (!result.Succeeded)
        {
            _logger.LogError(
                "Failed to reactivate teacher account {UserId}.",
                teacher.Id);

            TempData["ErrorMessage"] =
                "The account could not be reactivated. Please try again.";

            return RedirectToPage();
        }

        TempData["SuccessMessage"] =
            $"The account for {teacher.FullName} has been reactivated.";

        return RedirectToPage();
    }
    
    public async Task<IActionResult> OnPostDeleteAsync(string id)
{
    if (string.IsNullOrWhiteSpace(id))
    {
        TempData["ErrorMessage"] = "Invalid teacher account.";
        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    var teacher = await _userManager.FindByIdAsync(id);

    if (teacher is null)
    {
        TempData["ErrorMessage"] = "The teacher account could not be found.";
        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    // Never delete administrator accounts.
    if (await _userManager.IsInRoleAsync(teacher, "Admin"))
    {
        TempData["ErrorMessage"] =
            "Administrator accounts cannot be deleted from Teacher Management.";

        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    // Only allow deletion of teacher accounts.
    if (!await _userManager.IsInRoleAsync(teacher, "Teacher"))
    {
        TempData["ErrorMessage"] =
            "This account is not a teacher account.";

        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    // Require deactivation before permanent deletion.
    if (teacher.IsActive)
    {
        TempData["ErrorMessage"] =
            "Deactivate this teacher account before deleting it.";

        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    // Preserve historical test ownership.
    var hasCreatedTests = await _context.Tests
        .AnyAsync(test => test.CreatedByUserId == teacher.Id);

    if (hasCreatedTests)
    {
        TempData["ErrorMessage"] =
            $"The account for {teacher.FullName} cannot be permanently deleted " +
            "because it has created tests. Keep the account deactivated to preserve history.";

        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    var result = await _userManager.DeleteAsync(teacher);

    if (!result.Succeeded)
    {
        _logger.LogError(
            "Failed to delete teacher account {UserId}.",
            teacher.Id);

        TempData["ErrorMessage"] =
            "The teacher account could not be deleted. Please try again.";

        return RedirectToPage("/Teachers/Index", new { area = "Admin" });
    }

    TempData["SuccessMessage"] =
        $"The account for {teacher.FullName} has been permanently deleted.";

    return RedirectToPage("/Teachers/Index", new { area = "Admin" });
}
    private async Task LoadTeachersAsync()
    {
        var users = await _userManager.GetUsersInRoleAsync("Teacher");

        var teachers = new List<TeacherViewModel>();

        foreach (var user in users)
        {
            // Keep administrator accounts out of the teacher management list.
            if (await _userManager.IsInRoleAsync(user, "Admin"))
            {
                continue;
            }

            teachers.Add(new TeacherViewModel
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                IsActive = user.IsActive
            });
        }

        Teachers = teachers
            .OrderBy(teacher => teacher.FullName)
            .ToList();
    }
}