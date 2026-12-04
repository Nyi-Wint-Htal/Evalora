using System.ComponentModel.DataAnnotations;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

[EnableRateLimiting(RateLimitPolicies.Account)]
public class EmailModel : ManagePageModel
{
    private readonly AccountEmails _emails;
    private readonly TimeProvider _time;

    public EmailModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AccountEmails emails, TimeProvider time)
        : base(users, signIn)
    {
        _emails = emails;
        _time = time;
    }

    public bool CanSend => _emails.CanSend;

    [BindProperty] public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required(ErrorMessage = "Enter the new email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address, like name@school.ac.th.")]
        [StringLength(256)]
        [Display(Name = "New email")]
        public string NewEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your current password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Current password")]
        public string CurrentPassword { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        // The new-email field always starts empty.
        Input = new InputModel();
        return Page();
    }

    public async Task<IActionResult> OnPostChangeAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (!CanSend)
        {
            return Done("Email changes need email delivery, which isn't set up. Ask an administrator to change your email.", "error");
        }
        if (!ModelState.IsValid) return Page();

        var newEmail = Input.NewEmail.Trim();
        if (string.Equals(newEmail, CurrentUser.Email, StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("Input.NewEmail", "That's already your email address.");
            return Page();
        }
        if (!await IsEmailAvailableAsync(newEmail))
        {
            ModelState.AddModelError("Input.NewEmail", "That email address can't be used. It may belong to another account.");
            return Page();
        }
        if (!await VerifyPasswordAsync(Input.CurrentPassword, "Input.CurrentPassword")) return Page();

        var token = await Users.GenerateChangeEmailTokenAsync(CurrentUser, newEmail);
        var sent = await _emails.SendEmailChangeAsync(CurrentUser, newEmail,
            _emails.EmailChangeLink(CurrentUser.Id, newEmail, token));
        if (!sent)
        {
            return Done("We couldn't send the confirmation email, so nothing was changed. Try again later.", "error");
        }

        CurrentUser.PendingEmail = newEmail;
        CurrentUser.PendingEmailRequestedAt = _time.GetUtcNow().UtcDateTime;
        await Users.UpdateAsync(CurrentUser);
        return Done($"We sent a confirmation link to {newEmail}. Your email stays {CurrentUser.Email} until you open it.", "info");
    }

    public async Task<IActionResult> OnPostResendAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (!CanSend || string.IsNullOrEmpty(CurrentUser.PendingEmail)) return RedirectToPage();

        var pending = CurrentUser.PendingEmail;
        var token = await Users.GenerateChangeEmailTokenAsync(CurrentUser, pending);
        var sent = await _emails.SendEmailChangeAsync(CurrentUser, pending,
            _emails.EmailChangeLink(CurrentUser.Id, pending, token));
        if (!sent) return Done("We couldn't send the email. Try again later.", "error");

        CurrentUser.PendingEmailRequestedAt = _time.GetUtcNow().UtcDateTime;
        await Users.UpdateAsync(CurrentUser);
        return Done($"We sent a new confirmation link to {pending}.", "info");
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (string.IsNullOrEmpty(CurrentUser.PendingEmail)) return RedirectToPage();

        // Links already sent stop working: confirmation requires a matching pending address.
        CurrentUser.PendingEmail = null;
        CurrentUser.PendingEmailRequestedAt = null;
        await Users.UpdateAsync(CurrentUser);
        return Done("Email change cancelled. Your email address is unchanged.");
    }

    public async Task<IActionResult> OnPostVerifyAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (!CanSend || CurrentUser.EmailConfirmed || string.IsNullOrEmpty(CurrentUser.Email)) return RedirectToPage();

        // Confirming the current address is an "email change" to the same address.
        var token = await Users.GenerateChangeEmailTokenAsync(CurrentUser, CurrentUser.Email);
        var sent = await _emails.SendEmailChangeAsync(CurrentUser, CurrentUser.Email,
            _emails.EmailChangeLink(CurrentUser.Id, CurrentUser.Email, token));
        return sent
            ? Done($"We sent a verification link to {CurrentUser.Email}.", "info")
            : Done("We couldn't send the email. Try again later.", "error");
    }

    private Task<bool> IsEmailAvailableAsync(string email)
    {
        var normalizedEmail = Users.NormalizeEmail(email);
        var normalizedName = Users.NormalizeName(email);
        return Users.Users.AllAsync(u => u.Id == CurrentUser.Id ||
            (u.NormalizedEmail != normalizedEmail && u.NormalizedUserName != normalizedName));
    }
}
