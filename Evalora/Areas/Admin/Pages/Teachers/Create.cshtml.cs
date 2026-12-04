using Evalora.Areas.Admin.Pages.Shared;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Evalora.Areas.Admin.Pages.Teachers;

[Authorize(Roles = Roles.Admin)]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class CreateModel : CreateStaffPageModel
{
    public CreateModel(UserManager<ApplicationUser> users, StaffAccounts accounts) : base(users, accounts) { }

    protected override string Role => Roles.Teacher;

    public void OnGet() { }

    public Task<IActionResult> OnPostAsync() => CreateAsync();
}
