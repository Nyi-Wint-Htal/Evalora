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

namespace Evalora.Areas.Admin.Pages.Admins;

[Authorize(Roles = Roles.SuperAdmin)]
[EnableRateLimiting(RateLimitPolicies.Account)]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly StaffAccounts _accounts;
    private readonly TimeProvider _time;

    public IndexModel(EvaloraDbContext db, UserManager<ApplicationUser> users, StaffAccounts accounts, TimeProvider time)
    {
        _db = db;
        _users = users;
        _accounts = accounts;
        _time = time;
    }

    public record AdminRow(string Id, string FullName, string UserName, string Email, bool IsSuperAdmin, bool IsActive, bool AwaitingActivation, bool IsSelf);

    public List<AdminRow> Admins { get; private set; } = new();
    public List<AccountInvitation> Invitations { get; private set; } = new();
    public IssuedLink? Issued { get; private set; }
    public DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostRevokeInvitationAsync(int id)
    {
        var done = await _accounts.RevokeInvitationAsync(id, _users.GetUserId(User)!, Roles.Admin);
        TempData[done ? "SuccessMessage" : "ErrorMessage"] = done ? "Invitation revoked. The link no longer works." : "That invitation is no longer open.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReissueInvitationAsync(int id, bool sendEmail = true)
    {
        var old = await _db.AccountInvitations.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == id && i.Role == Roles.Admin && i.Kind == InvitationKind.Invite && i.AcceptedAt == null);
        if (old is null)
        {
            TempData["ErrorMessage"] = "That invitation can't be reissued.";
            return RedirectToPage();
        }
        if (!await _accounts.IsEmailFreeAsync(old.Email) && await _users.FindByEmailAsync(old.Email) is not null)
        {
            TempData["ErrorMessage"] = "An account with that email address already exists.";
            return RedirectToPage();
        }
        Issued = await _accounts.IssueInvitationAsync(InvitationKind.Invite, Roles.Admin, old.Email, old.FullName ?? old.Email,
            null, _users.GetUserId(User)!, sendEmail);
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        var me = _users.GetUserId(User);
        var superIds = (await _users.GetUsersInRoleAsync(Roles.SuperAdmin)).Select(u => u.Id).ToHashSet();
        Admins = (await _users.GetUsersInRoleAsync(Roles.Admin))
            .Select(u => new AdminRow(u.Id, u.FullName, u.UserName ?? "", u.Email ?? "", superIds.Contains(u.Id), u.IsActive,
                string.IsNullOrEmpty(u.PasswordHash), u.Id == me))
            .OrderByDescending(a => a.IsSuperAdmin).ThenBy(a => a.FullName)
            .ToList();
        Invitations = await _db.AccountInvitations.AsNoTracking()
            .Where(i => i.Role == Roles.Admin && i.Kind == InvitationKind.Invite && i.AcceptedAt == null && i.RevokedAt == null)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync();
    }
}
