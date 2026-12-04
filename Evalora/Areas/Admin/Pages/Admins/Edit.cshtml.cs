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
public class EditModel : EditStaffPageModel
{
    private readonly ActivityLog _log;
    private readonly Services.Accounts.SessionService _sessions;

    public EditModel(UserManager<ApplicationUser> users, StaffAccounts accounts, ActivityLog log, Services.Accounts.SessionService sessions)
        : base(users, accounts)
    {
        _log = log;
        _sessions = sessions;
    }

    public override string ListPage => "/Admins/Index";
    public override string Noun => "administrator";
    public bool IsAlsoTeacher { get; private set; }

    // Administrators only. The Super Admin is never editable here, and nobody edits themselves here.
    protected override async Task<bool> CanManageAsync(ApplicationUser target)
    {
        var ok = await Users.IsInRoleAsync(target, Roles.Admin) && !await Users.IsInRoleAsync(target, Roles.SuperAdmin);
        if (ok) IsAlsoTeacher = await Users.IsInRoleAsync(target, Roles.Teacher);
        return ok;
    }

    /// <summary>Removes administrator access. An account with no other role is also deactivated.</summary>
    public async Task<IActionResult> OnPostRevokeAdminAsync(string? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        var removed = await Users.RemoveFromRoleAsync(Target, Roles.Admin);
        if (!removed.Succeeded)
        {
            TempData["ErrorMessage"] = "Administrator access couldn't be removed. Try again.";
            return RedirectToPage(new { id });
        }
        if (!IsAlsoTeacher)
        {
            Target.IsActive = false;
            await Users.UpdateAsync(Target);
        }
        await Users.UpdateSecurityStampAsync(Target);
        await _sessions.RevokeAllAsync(Target.Id, "Administrator access removed");
        await _log.RecordAsync(ActorId, "admin.revoke", Roles.Admin, Target.Id,
            $"Removed administrator access from {Target.FullName} (@{Target.UserName})" + (IsAlsoTeacher ? "; they remain a teacher." : " and deactivated the account."));
        TempData["SuccessMessage"] = IsAlsoTeacher
            ? $"{Target.FullName} is no longer an administrator. They can still sign in as a teacher."
            : $"{Target.FullName} is no longer an administrator, and the account was deactivated.";
        return RedirectToPage("/Admins/Index");
    }
}
