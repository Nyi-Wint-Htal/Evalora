using System.ComponentModel.DataAnnotations;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

[EnableRateLimiting(RateLimitPolicies.Account)]
public class IndexModel : ManagePageModel
{
    private readonly AccountEmails _emails;
    private readonly SessionService _sessions;

    public IndexModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AccountEmails emails, SessionService sessions)
        : base(users, signIn)
    {
        _emails = emails;
        _sessions = sessions;
    }

    [BindProperty] public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your display name.")]
        [StringLength(100, ErrorMessage = "Keep the display name under 100 characters.")]
        [Display(Name = "Display name")]
        public string DisplayName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a username.")]
        [StringLength(256)]
        public string Username { get; set; } = string.Empty;

        [StringLength(24, ErrorMessage = "Keep the phone number under 24 characters.")]
        [Display(Name = "Phone (optional)")]
        public string? Phone { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        Input = new InputModel
        {
            DisplayName = CurrentUser.FullName,
            Username = CurrentUser.UserName ?? string.Empty,
            Phone = CurrentUser.PhoneNumber
        };
        return Page();
    }

    /// <summary>Live availability check while typing. Returns only "available or not", never who owns a name.</summary>
    public async Task<IActionResult> OnGetCheckUsernameAsync(string? value)
    {
        if (!await LoadUserAsync()) return Unauthorized();
        value = value?.Trim() ?? string.Empty;
        var error = UsernameRules.FormatError(value, CurrentUser.Email);
        if (error != null) return new JsonResult(new { available = false, message = error });
        if (string.Equals(value, CurrentUser.UserName, StringComparison.OrdinalIgnoreCase))
            return new JsonResult(new { available = true, message = "This is your current username." });
        var free = await UsernameRules.IsAvailableAsync(Users, value, CurrentUser.Id);
        return new JsonResult(new { available = free, message = free ? "Available." : "That username is already taken." });
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadUserAsync()) return Challenge();

        var username = Input.Username?.Trim() ?? string.Empty;
        var phone = PhoneRules.Normalize(Input.Phone);
        var formatError = UsernameRules.FormatError(username, CurrentUser.Email);
        if (formatError != null) ModelState.AddModelError("Input.Username", formatError);
        if (!PhoneRules.IsValid(phone)) ModelState.AddModelError("Input.Phone", "Enter a phone number using digits, spaces, brackets, dashes and an optional leading +.");

        var usernameChanged = !string.Equals(username, CurrentUser.UserName, StringComparison.Ordinal);
        if (usernameChanged && formatError is null &&
            !string.Equals(username, CurrentUser.UserName, StringComparison.OrdinalIgnoreCase) &&
            !await UsernameRules.IsAvailableAsync(Users, username, CurrentUser.Id))
        {
            ModelState.AddModelError("Input.Username", "That username is already taken.");
        }

        if (!ModelState.IsValid) return Page();

        if (usernameChanged)
        {
            var result = await Users.SetUserNameAsync(CurrentUser, username);
            if (!result.Succeeded)
            {
                AddErrors(result, "Input.Username");
                return Page();
            }
        }

        CurrentUser.FullName = Input.DisplayName.Trim();
        CurrentUser.PhoneNumber = phone;
        var update = await Users.UpdateAsync(CurrentUser);
        if (!update.Succeeded)
        {
            AddErrors(update);
            return Page();
        }

        // The username is part of the sign-in cookie; reissue it for this browser.
        await SignIn.RefreshSignInAsync(CurrentUser);

        if (usernameChanged)
        {
            // Changing the username changes the security stamp, which ends other sign-ins.
            await _sessions.RevokeAllAsync(CurrentUser.Id, "Username changed", SessionService.GetSessionId(User));
            await _emails.NotifyAccountChangeAsync(CurrentUser, $"Your Evalora username was changed to \"{username}\".");
        }

        return Done(usernameChanged
            ? $"Profile saved. Your username is now {username}. Other browsers were signed out."
            : "Profile saved.");
    }
}
