using Evalora.Data;
using Microsoft.EntityFrameworkCore;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Evalora.Services.Accounts;
namespace Evalora.Areas.Admin.Pages.Teachers;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<IndexModel> _logger;
    private readonly StaffAccounts _accounts;
    private readonly ActivityLog _log;

    public IndexModel(
        EvaloraDbContext context,
        UserManager<ApplicationUser> userManager,
        ILogger<IndexModel> logger,
        StaffAccounts accounts,
        ActivityLog log)
    {
        _context = context;
        _userManager = userManager;
        _logger = logger;
        _accounts = accounts;
        _log = log;
    }

    public List<TeacherViewModel> Teachers { get; private set; } = new();

    public class TeacherViewModel
    {
        public string Id { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public bool AwaitingActivation { get; set; }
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

        await _accounts.SetActiveAsync(teacher, false, _userManager.GetUserId(User)!);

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

        await _accounts.SetActiveAsync(teacher, true, _userManager.GetUserId(User)!);

        TempData["SuccessMessage"] =
            $"The account for {teacher.FullName} has been reactivated.";

        return RedirectToPage();
    }
    
    public async Task<IActionResult> OnPostDeleteAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            TempData["ErrorMessage"] = "Invalid teacher ID.";
            return RedirectToPage();
        }

        var teacher = await _userManager.FindByIdAsync(id);

        // Only teacher accounts can be deleted here; never administrators.
        if (teacher == null ||
            !await _userManager.IsInRoleAsync(teacher, Roles.Teacher) ||
            await _userManager.IsInRoleAsync(teacher, Roles.Admin))
        {
            TempData["ErrorMessage"] = "Teacher not found.";
            return RedirectToPage();
        }

        // Prevent deleting a teacher who has created assessments.
        var hasCreatedTests = await _context.Tests
            .AnyAsync(t => t.CreatedByUserId == id);

        if (hasCreatedTests)
        {
            TempData["ErrorMessage"] =
                "Cannot delete this teacher because they have created assessments. Deactivate the account instead.";

            return RedirectToPage();
        }

        // Prevent deleting a teacher who has assessment assignments.
        var hasAssessmentAssignments = await _context.TeacherAssessments
            .AnyAsync(ta => ta.TeacherId == id);

        if (hasAssessmentAssignments)
        {
            TempData["ErrorMessage"] =
                "Cannot delete this teacher because they have assessment assignments. Deactivate the account instead.";

            return RedirectToPage();
        }

        try
        {
            var result = await _userManager.DeleteAsync(teacher);

            if (result.Succeeded)
            {
                await _log.RecordAsync(_userManager.GetUserId(User)!, "account.delete", Roles.Teacher, id,
                    $"Deleted the teacher account {teacher.FullName} ({teacher.Email}).");
                TempData["SuccessMessage"] = "Teacher deleted successfully.";
            }
            else
            {
                TempData["ErrorMessage"] =
                    "Could not delete the teacher: " +
                    string.Join(" ", result.Errors.Select(e => e.Description));
            }
        }
        catch (DbUpdateException)
        {
            TempData["ErrorMessage"] =
                "This teacher is linked to existing records and cannot be permanently deleted. Deactivate the account instead.";
        }

        return RedirectToPage();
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
                UserName = user.UserName ?? string.Empty,
                IsActive = user.IsActive,
                AwaitingActivation = string.IsNullOrEmpty(user.PasswordHash)
            });
        }

        Teachers = teachers
            .OrderBy(teacher => teacher.FullName)
            .ToList();
    }
}