using Evalora.Areas.Admin.Pages.Shared;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Evalora.Areas.Admin.Pages.Admins;

[Authorize(Roles = Roles.SuperAdmin)]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class AddModel : CreateStaffPageModel
{
    public AddModel(UserManager<ApplicationUser> users, StaffAccounts accounts) : base(users, accounts) { }

    protected override string Role => Roles.Admin;

    /// <summary>"invite": they choose their own username and password. "create": you set the username now.</summary>
    [BindProperty] public string Mode { get; set; } = "invite";

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Mode != "create")
        {
            Mode = "invite";
            ModelState.Remove("Input.Username");
            ModelState.Remove("Input.Phone");
            if (!ModelState.IsValid) return Page();
            if (!await Accounts.IsEmailFreeAsync(Email))
            {
                ModelState.AddModelError(nameof(Email), "That email address is already used by another account or a pending invitation.");
                return Page();
            }
            Issued = await Accounts.IssueInvitationAsync(InvitationKind.Invite, Roles.Admin, Email, Input.DisplayName,
                null, Users.GetUserId(User)!, SendEmail);
            ModelState.Clear();
            return Page();
        }
        return await CreateAsync();
    }
}
