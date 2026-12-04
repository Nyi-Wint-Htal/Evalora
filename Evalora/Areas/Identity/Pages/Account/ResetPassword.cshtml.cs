using System.ComponentModel.DataAnnotations;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Evalora.Areas.Identity.Pages.Account;

/// <summary>Choose a new password from a single-use link (token in the URL fragment).</summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class ResetPasswordModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SessionService _sessions;
    private readonly AccountEmails _emails;

    public ResetPasswordModel(UserManager<ApplicationUser> users, SessionService sessions, AccountEmails emails)
    {
        _users = users;
        _sessions = sessions;
        _emails = emails;
    }

    public bool Invalid { get; private set; }

    [BindProperty] public string? Uid { get; set; }
    [BindProperty] public string? Token { get; set; }

    [BindProperty]
    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(128, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
    [DataType(DataType.Password)]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [BindProperty]
    [Required(ErrorMessage = "Type the new password again.")]
    [DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords don't match.")]
    [Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (string.IsNullOrEmpty(Uid) || string.IsNullOrEmpty(Token))
        {
            Invalid = true;
            return Page();
        }
        if (!ModelState.IsValid) return Page();

        var user = await _users.FindByIdAsync(Uid);
        if (user is null || !user.IsActive)
        {
            Invalid = true;
            return Page();
        }

        var result = await _users.ResetPasswordAsync(user, Token, NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "InvalidToken"))
            {
                Invalid = true;
                return Page();
            }
            foreach (var error in result.Errors) ModelState.AddModelError(nameof(NewPassword), error.Description);
            return Page();
        }

        // A reset proves control of the account: clear any lockout and end every sign-in.
        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await _sessions.RevokeAllAsync(user.Id, "Password reset");
        await _emails.NotifyAccountChangeAsync(user, "Your Evalora password was reset using a reset link.");

        TempData["StatusMessage"] = "Password changed. Sign in with your new password.";
        return RedirectToPage("./Login");
    }
}
