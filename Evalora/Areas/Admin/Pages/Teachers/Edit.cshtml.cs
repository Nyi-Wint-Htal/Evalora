using Evalora.Areas.Admin.Pages.Shared;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace Evalora.Areas.Admin.Pages.Teachers;

[Authorize(Roles = Roles.Admin)]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class EditModel : EditStaffPageModel
{
    public EditModel(UserManager<ApplicationUser> users, StaffAccounts accounts) : base(users, accounts) { }

    public override string ListPage => "/Teachers/Index";
    public override string Noun => "teacher";

    // Teacher accounts only; administrators are managed by the Super Admin.
    protected override async Task<bool> CanManageAsync(ApplicationUser target) =>
        await Users.IsInRoleAsync(target, Roles.Teacher) && !await Users.IsInRoleAsync(target, Roles.Admin);
}
