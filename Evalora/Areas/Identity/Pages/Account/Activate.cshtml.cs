using System.ComponentModel.DataAnnotations;
using Evalora.Configuration;
using Evalora.Data;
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
/// Accept an invitation or activate a pre-created account. The token is in
/// the URL fragment; the page looks it up and completes it by POST only.
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class ActivateModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly ActivityLog _log;
    private readonly TimeProvider _time;

    public ActivateModel(EvaloraDbContext db, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        ActivityLog log, TimeProvider time)
    {
        _db = db;
        _users = users;
        _signIn = signIn;
        _log = log;
        _time = time;
    }

    [BindProperty] public string? Token { get; set; }
    [BindProperty] public InputModel Input { get; set; } = new();

    public AccountInvitation? Invitation { get; private set; }
    public string? ExistingUsername { get; private set; }
    public bool Invalid { get; private set; }

    public class InputModel
    {
        [StringLength(64)]
        public string? Username { get; set; }

        [StringLength(100)]
        [Display(Name = "Display name")]
        public string? DisplayName { get; set; }

        [Required(ErrorMessage = "Choose a password.")]
        [StringLength(128, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Type the password again.")]
        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "The passwords don't match.")]
        [Display(Name = "Confirm password")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public void OnGet() { }

    /// <summary>Step 1: the script posts the token from the fragment to show who the link is for.</summary>
    public async Task<IActionResult> OnPostLookupAsync()
    {
        ModelState.Clear();
        if (!await LoadAsync()) { Invalid = true; return Page(); }
        Input = new InputModel
        {
            DisplayName = Invitation!.FullName,
            Username = Invitation.Kind == InvitationKind.Invite
                ? await UsernameRules.SuggestAsync(_users, Invitation.FullName ?? Invitation.Email)
                : null
        };
        return Page();
    }

    /// <summary>Step 2: set the password (and username for invitations) and sign in.</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadAsync()) { Invalid = true; return Page(); }
        var invitation = Invitation!;

        if (invitation.Kind == InvitationKind.Invite)
        {
            var username = Input.Username?.Trim() ?? string.Empty;
            var error = UsernameRules.FormatError(username);
            if (error != null) ModelState.AddModelError("Input.Username", error);
            else if (!await UsernameRules.IsAvailableAsync(_users, username))
                ModelState.AddModelError("Input.Username", "That username is already taken.");
            if (string.IsNullOrWhiteSpace(Input.DisplayName))
                ModelState.AddModelError("Input.DisplayName", "Enter your display name.");
        }
        if (!ModelState.IsValid) return Page();

        var now = _time.GetUtcNow().UtcDateTime;
        ApplicationUser user;
        await using var transaction = await _db.Database.BeginTransactionAsync();

        if (invitation.Kind == InvitationKind.Invite)
        {
            if (await _users.FindByEmailAsync(invitation.Email) is not null)
            {
                ModelState.AddModelError(string.Empty, "An account with this email address already exists. Ask the administrator for a new invitation.");
                return Page();
            }
            user = new ApplicationUser
            {
                UserName = Input.Username!.Trim(),
                Email = invitation.Email,
                FullName = Input.DisplayName!.Trim(),
                // Opening an emailed link proves the address; a manually shared link doesn't.
                EmailConfirmed = invitation.DeliveredByEmail,
                IsActive = true
            };
            var created = await _users.CreateAsync(user, Input.Password);
            if (!created.Succeeded)
            {
                foreach (var e in created.Errors) ModelState.AddModelError(e.Code.Contains("Password") ? "Input.Password" : string.Empty, e.Description);
                return Page();
            }
            var role = await _users.AddToRoleAsync(user, invitation.Role);
            if (!role.Succeeded) throw new InvalidOperationException("Could not assign the invited role.");
        }
        else
        {
            user = (await _users.FindByIdAsync(invitation.UserId!))!;
            if (!user.IsActive || !string.IsNullOrEmpty(user.PasswordHash))
            {
                Invalid = true;
                return Page();
            }
            var added = await _users.AddPasswordAsync(user, Input.Password);
            if (!added.Succeeded)
            {
                foreach (var e in added.Errors) ModelState.AddModelError("Input.Password", e.Description);
                return Page();
            }
            if (invitation.DeliveredByEmail && string.Equals(user.Email, invitation.Email, StringComparison.OrdinalIgnoreCase))
            {
                user.EmailConfirmed = true;
                await _users.UpdateAsync(user);
            }
        }

        invitation.AcceptedAt = now;
        invitation.UserId = user.Id;
        _log.Add(user.Id, invitation.Kind == InvitationKind.Invite ? "invitation.accept" : "activation.complete",
            invitation.Role, user.Id, $"{user.FullName} (@{user.UserName}) activated their {StaffAccounts.RoleLabel(invitation.Role)} account.");
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        await _signIn.SignInAsync(user, isPersistent: false);
        return LocalRedirect(invitation.Role == Roles.Teacher ? "/Teacher" : "/Admin");
    }

    private async Task<bool> LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(Token) || Token.Length > 100) return false;
        var hash = AccountTokens.Hash(Token.Trim());
        var now = _time.GetUtcNow().UtcDateTime;
        Invitation = await _db.AccountInvitations.FirstOrDefaultAsync(i => i.TokenHash == hash);
        if (Invitation is null || !Invitation.IsPending(now)) return false;
        if (Invitation.Kind == InvitationKind.Activation)
        {
            var user = Invitation.UserId is null ? null : await _users.FindByIdAsync(Invitation.UserId);
            if (user is null || !user.IsActive || !string.IsNullOrEmpty(user.PasswordHash)) return false;
            ExistingUsername = user.UserName;
        }
        return true;
    }
}
