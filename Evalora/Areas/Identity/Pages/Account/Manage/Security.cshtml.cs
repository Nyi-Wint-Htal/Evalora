using System.ComponentModel.DataAnnotations;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

[EnableRateLimiting(RateLimitPolicies.Account)]
public class SecurityModel : ManagePageModel
{
    private readonly AccountEmails _emails;
    private readonly SessionService _sessions;

    public SecurityModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AccountEmails emails, SessionService sessions)
        : base(users, signIn)
    {
        _emails = emails;
        _sessions = sessions;
    }

    public bool CanSend => _emails.CanSend;
    public int OtherSessionCount { get; private set; }

    [BindProperty] public PasswordInput Input { get; set; } = new();

    public class PasswordInput
    {
        [Required(ErrorMessage = "Enter your current password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Current password")]
        public string CurrentPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a new password.")]
        [StringLength(128, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Type the new password again.")]
        [DataType(DataType.Password)]
        [Compare(nameof(NewPassword), ErrorMessage = "The passwords don't match.")]
        [Display(Name = "Confirm new password")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        await LoadSessionsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostChangePasswordAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        await LoadSessionsAsync();
        if (!ModelState.IsValid) return Page();

        if (Input.NewPassword == Input.CurrentPassword)
        {
            ModelState.AddModelError("Input.NewPassword", "Choose a password that's different from your current one.");
            return Page();
        }
        if (!await VerifyPasswordAsync(Input.CurrentPassword, "Input.CurrentPassword")) return Page();

        var result = await Users.ChangePasswordAsync(CurrentUser, Input.CurrentPassword, Input.NewPassword);
        if (!result.Succeeded)
        {
            AddErrors(result, "Input.NewPassword");
            return Page();
        }

        // The security stamp changed, which ends every other sign-in. Keep this one.
        await SignIn.RefreshSignInAsync(CurrentUser);
        await _sessions.RevokeAllAsync(CurrentUser.Id, "Password changed", SessionService.GetSessionId(User));
        await _emails.NotifyAccountChangeAsync(CurrentUser, "Your Evalora password was changed.");

        return Done("Password changed. You're still signed in here; other browsers were signed out.");
    }

    public async Task<IActionResult> OnPostSendResetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (!CanSend || string.IsNullOrEmpty(CurrentUser.Email)) return RedirectToPage();

        var token = await Users.GeneratePasswordResetTokenAsync(CurrentUser);
        var sent = await _emails.SendPasswordResetAsync(CurrentUser, _emails.PasswordResetLink(CurrentUser.Id, token));
        return sent
            ? Done($"We sent a password reset link to {CurrentUser.Email}. It expires in 24 hours.", "info")
            : Done("We couldn't send the email. Try again later.", "error");
    }

    private async Task LoadSessionsAsync()
    {
        var current = SessionService.GetSessionId(User);
        OtherSessionCount = (await _sessions.ListActiveAsync(CurrentUser.Id)).Count(s => s.Id != current);
    }
}
