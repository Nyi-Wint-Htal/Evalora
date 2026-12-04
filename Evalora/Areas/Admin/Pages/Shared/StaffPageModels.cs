using System.ComponentModel.DataAnnotations;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Areas.Admin.Pages.Shared;

public class ProfileInput
{
    [Required(ErrorMessage = "Enter a display name.")]
    [StringLength(100, ErrorMessage = "Keep the display name under 100 characters.")]
    [Display(Name = "Display name")]
    public string DisplayName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a username.")]
    [StringLength(64)]
    public string Username { get; set; } = string.Empty;

    [StringLength(24)]
    [Display(Name = "Phone (optional)")]
    public string? Phone { get; set; }
}

public static class StaffForm
{
    /// <summary>Validates username and phone into ModelState. Returns the trimmed username.</summary>
    public static async Task<string> ValidateAsync(PageModel page, UserManager<ApplicationUser> users, ProfileInput input, string prefix, ApplicationUser? existing)
    {
        var username = input.Username?.Trim() ?? string.Empty;
        var error = UsernameRules.FormatError(username, existing?.Email);
        if (error != null) page.ModelState.AddModelError($"{prefix}.Username", error);
        else if (!string.Equals(username, existing?.UserName, StringComparison.OrdinalIgnoreCase) &&
                 !await UsernameRules.IsAvailableAsync(users, username, existing?.Id))
            page.ModelState.AddModelError($"{prefix}.Username", "That username is already taken.");
        if (!PhoneRules.IsValid(PhoneRules.Normalize(input.Phone)))
            page.ModelState.AddModelError($"{prefix}.Phone", "Enter a phone number using digits, spaces, brackets, dashes and an optional leading +.");
        return username;
    }

    public static async Task<JsonResult> CheckUsernameAsync(UserManager<ApplicationUser> users, string? value, ApplicationUser? existing)
    {
        value = value?.Trim() ?? string.Empty;
        var error = UsernameRules.FormatError(value, existing?.Email);
        if (error != null) return new JsonResult(new { available = false, message = error });
        if (existing != null && string.Equals(value, existing.UserName, StringComparison.OrdinalIgnoreCase))
            return new JsonResult(new { available = true, message = "This is the current username." });
        var free = await UsernameRules.IsAvailableAsync(users, value, existing?.Id);
        return new JsonResult(new { available = free, message = free ? "Available." : "That username is already taken." });
    }
}

/// <summary>Create an account now; the person sets their password from an activation link.</summary>
public abstract class CreateStaffPageModel : PageModel
{
    protected CreateStaffPageModel(UserManager<ApplicationUser> users, StaffAccounts accounts)
    {
        Users = users;
        Accounts = accounts;
    }

    protected UserManager<ApplicationUser> Users { get; }
    protected StaffAccounts Accounts { get; }
    protected abstract string Role { get; }

    public bool CanSend => Accounts.CanSend;
    public IssuedLink? Issued { get; protected set; }

    [BindProperty] public ProfileInput Input { get; set; } = new();

    [BindProperty]
    [Required(ErrorMessage = "Enter an email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address, like name@school.ac.th.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [BindProperty] public bool SendEmail { get; set; } = true;

    public Task<JsonResult> OnGetCheckUsernameAsync(string? value) => StaffForm.CheckUsernameAsync(Users, value, null);

    protected async Task<IActionResult> CreateAsync()
    {
        var username = await StaffForm.ValidateAsync(this, Users, Input, nameof(Input), null);
        if (ModelState.IsValid && !await Accounts.IsEmailFreeAsync(Email))
            ModelState.AddModelError(nameof(Email), "That email address is already used by another account or a pending invitation.");
        if (!ModelState.IsValid) return Page();

        var actorId = Users.GetUserId(User)!;
        var (user, result) = await Accounts.CreatePendingAccountAsync(Role, Input.DisplayName, username, Email, Input.Phone, actorId);
        if (user is null)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return Page();
        }
        Issued = await Accounts.IssueInvitationAsync(InvitationKind.Activation, Role, user.Email!, user.FullName, user, actorId, SendEmail);
        ModelState.Clear();
        return Page();
    }
}

/// <summary>Edit another staff account. Subclasses decide which targets the signed-in user may manage.</summary>
public abstract class EditStaffPageModel : PageModel
{
    protected EditStaffPageModel(UserManager<ApplicationUser> users, StaffAccounts accounts)
    {
        Users = users;
        Accounts = accounts;
    }

    protected UserManager<ApplicationUser> Users { get; }
    protected StaffAccounts Accounts { get; }

    public ApplicationUser Target { get; private set; } = null!;
    public string TargetRole { get; private set; } = string.Empty;
    public bool HasPassword { get; private set; }
    public AccountInvitation? OpenActivation { get; private set; }
    public IssuedLink? Issued { get; private set; }
    public bool CanSend => Accounts.CanSend;
    public abstract string ListPage { get; }
    public abstract string Noun { get; }

    [BindProperty] public ProfileInput Input { get; set; } = new();
    [BindProperty] public string? NewEmail { get; set; }
    [BindProperty] public bool SendEmail { get; set; } = true;

    /// <summary>Returns false if the signed-in user may not manage this account (the page then answers 404).</summary>
    protected abstract Task<bool> CanManageAsync(ApplicationUser target);

    protected string ActorId => Users.GetUserId(User)!;

    protected async Task<bool> LoadAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        var target = await Users.FindByIdAsync(id);
        if (target is null || target.Id == ActorId || !await CanManageAsync(target)) return false;
        Target = target;
        TargetRole = await Accounts.RoleOfAsync(target);
        HasPassword = Accounts.HasPassword(target);
        OpenActivation = HasPassword ? null : await Accounts.OpenActivationAsync(target.Id);
        return true;
    }

    private void Fill()
    {
        Input = new ProfileInput { DisplayName = Target.FullName, Username = Target.UserName ?? "", Phone = Target.PhoneNumber };
        NewEmail = null;
    }

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        Fill();
        return Page();
    }

    public async Task<IActionResult> OnGetCheckUsernameAsync(string? id, string? value)
    {
        if (!await LoadAsync(id)) return NotFound();
        return await StaffForm.CheckUsernameAsync(Users, value, Target);
    }

    public async Task<IActionResult> OnPostProfileAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        ModelState.Remove(nameof(NewEmail));
        var username = await StaffForm.ValidateAsync(this, Users, Input, nameof(Input), Target);
        if (!ModelState.IsValid) return Page();
        var result = await Accounts.UpdateProfileAsync(Target, Input.DisplayName, username, Input.Phone, ActorId);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return Page();
        }
        TempData["SuccessMessage"] = $"Saved {Target.FullName}'s profile.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostEmailAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        var outcome = await Accounts.ChangeEmailAsync(Target, NewEmail ?? string.Empty, ActorId);
        switch (outcome)
        {
            case EmailChangeOutcome.Invalid:
                ModelState.AddModelError(nameof(NewEmail), "Enter a valid email address, like name@school.ac.th.");
                break;
            case EmailChangeOutcome.Taken:
                ModelState.AddModelError(nameof(NewEmail), "That email address is already used by another account or a pending invitation.");
                break;
            case EmailChangeOutcome.Unchanged:
                ModelState.AddModelError(nameof(NewEmail), "That's already the account's email address.");
                break;
            case EmailChangeOutcome.SendFailed:
                ModelState.AddModelError(nameof(NewEmail), "The confirmation email couldn't be sent, so nothing changed. Try again later.");
                break;
            case EmailChangeOutcome.VerificationSent:
                TempData["SuccessMessage"] = $"Confirmation link sent to {NewEmail!.Trim()}. The email changes once it's opened.";
                return RedirectToPage(new { id });
            case EmailChangeOutcome.ChangedUnverified:
                TempData["SuccessMessage"] = $"Email changed to {NewEmail!.Trim()}. It's marked not verified because email delivery isn't set up.";
                return RedirectToPage(new { id });
        }
        Fill();
        NewEmail = NewEmail?.Trim();
        return Page();
    }

    public async Task<IActionResult> OnPostCancelEmailAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (!string.IsNullOrEmpty(Target.PendingEmail))
        {
            Target.PendingEmail = null;
            Target.PendingEmailRequestedAt = null;
            await Users.UpdateAsync(Target);
            TempData["SuccessMessage"] = "Pending email change cancelled.";
        }
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostResetLinkAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (!Target.IsActive || !HasPassword) return RedirectToPage(new { id });
        Issued = await Accounts.CreateResetLinkAsync(Target, ActorId, SendEmail);
        Fill();
        return Page();
    }

    public async Task<IActionResult> OnPostActivationAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (HasPassword || !Target.IsActive) return RedirectToPage(new { id });
        Issued = await Accounts.IssueInvitationAsync(InvitationKind.Activation, TargetRole == Roles.Teacher ? Roles.Teacher : Roles.Admin,
            Target.Email!, Target.FullName, Target, ActorId, SendEmail);
        OpenActivation = await Accounts.OpenActivationAsync(Target.Id);
        Fill();
        return Page();
    }

    public async Task<IActionResult> OnPostSetActiveAsync(string? id, bool active)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (Target.IsActive != active)
        {
            await Accounts.SetActiveAsync(Target, active, ActorId);
            TempData["SuccessMessage"] = active
                ? $"{Target.FullName} can sign in again."
                : $"{Target.FullName} was deactivated and signed out everywhere.";
        }
        return RedirectToPage(new { id });
    }
}
