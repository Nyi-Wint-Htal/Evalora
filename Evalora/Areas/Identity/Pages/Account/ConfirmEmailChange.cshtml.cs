using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Identity.Pages.Account;

/// <summary>
/// Opens from the email link. The token is in the URL fragment; a script
/// copies it into the form, and the change happens only on POST.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class ConfirmEmailChangeModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly AccountEmails _emails;
    private readonly SessionService _sessions;

    public ConfirmEmailChangeModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AccountEmails emails, SessionService sessions)
    {
        _users = users;
        _signIn = signIn;
        _emails = emails;
        _sessions = sessions;
    }

    public string? Outcome { get; private set; } // null (form), "ok", "invalid", "taken"
    public string? NewEmail { get; private set; }
    public bool SignedIn { get; private set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(string? uid, string? email, string? token)
    {
        if (string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(token))
        {
            Outcome = "invalid";
            return Page();
        }

        var user = await _users.FindByIdAsync(uid);
        var verifyingCurrent = user != null && string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase);
        if (user is null || !user.IsActive ||
            (!verifyingCurrent && !string.Equals(user.PendingEmail, email, StringComparison.OrdinalIgnoreCase)))
        {
            Outcome = "invalid";
            return Page();
        }

        if (!verifyingCurrent)
        {
            var normalizedEmail = _users.NormalizeEmail(email);
            var normalizedName = _users.NormalizeName(email);
            var taken = await _users.Users.AnyAsync(u => u.Id != user.Id &&
                (u.NormalizedEmail == normalizedEmail || u.NormalizedUserName == normalizedName));
            if (taken)
            {
                Outcome = "taken";
                return Page();
            }
        }

        var oldEmail = user.Email;
        var usernameWasEmail = string.Equals(user.UserName, oldEmail, StringComparison.OrdinalIgnoreCase);

        // Validates the token (single use: the security stamp changes on success).
        var result = await _users.ChangeEmailAsync(user, email, token);
        if (!result.Succeeded)
        {
            Outcome = "invalid";
            return Page();
        }

        if (usernameWasEmail && !verifyingCurrent)
        {
            await _users.SetUserNameAsync(user, email);
        }
        user.PendingEmail = null;
        user.PendingEmailRequestedAt = null;
        await _users.UpdateAsync(user);

        // The security stamp changed, ending every sign-in. Keep this browser
        // signed in if it belongs to the same person.
        Guid? keep = null;
        if (_users.GetUserId(User) == user.Id)
        {
            await _signIn.RefreshSignInAsync(user);
            keep = SessionService.GetSessionId(User);
            SignedIn = true;
        }
        await _sessions.RevokeAllAsync(user.Id, "Email changed", keep);

        if (!verifyingCurrent && oldEmail != null)
        {
            await _emails.NotifyAccountChangeAsync(user,
                $"The email address for your Evalora account was changed from {oldEmail} to {email}.", oldEmail);
        }

        Outcome = "ok";
        NewEmail = email;
        return Page();
    }
}
