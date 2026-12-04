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

[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class ForgotPasswordModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AccountEmails _emails;
    private readonly ILogger<ForgotPasswordModel> _logger;

    public ForgotPasswordModel(UserManager<ApplicationUser> users, AccountEmails emails, ILogger<ForgotPasswordModel> logger)
    {
        _users = users;
        _emails = emails;
        _logger = logger;
    }

    public bool CanSend => _emails.CanSend;
    public bool Submitted { get; private set; }

    [BindProperty]
    [Required(ErrorMessage = "Enter your username or email.")]
    [StringLength(256)]
    [Display(Name = "Username or email")]
    public string Login { get; set; } = string.Empty;

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanSend) return Page();
        if (!ModelState.IsValid) return Page();

        var login = Login.Trim();
        var user = login.Contains('@')
            ? await _users.FindByEmailAsync(login) ?? await _users.FindByNameAsync(login)
            : await _users.FindByNameAsync(login);

        // The same answer whether or not the account exists, so this page
        // can't be used to discover accounts.
        if (user is { IsActive: true } && !string.IsNullOrEmpty(user.Email))
        {
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var sent = await _emails.SendPasswordResetAsync(user, _emails.PasswordResetLink(user.Id, token));
            if (!sent) _logger.LogWarning("Password reset email could not be sent for account {UserId}.", user.Id);
        }

        Submitted = true;
        return Page();
    }
}
