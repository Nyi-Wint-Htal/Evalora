using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

public class SessionsModel : ManagePageModel
{
    private readonly SessionService _sessions;

    public SessionsModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, SessionService sessions)
        : base(users, signIn) => _sessions = sessions;

    public List<UserSession> Active { get; private set; } = new();
    public Guid? CurrentId { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        CurrentId = SessionService.GetSessionId(User);
        Active = await _sessions.ListActiveAsync(CurrentUser.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostRevokeAsync(Guid id)
    {
        if (!await LoadUserAsync()) return Challenge();
        if (id == SessionService.GetSessionId(User)) return RedirectToPage();
        // Scoped to the signed-in user: another user's session id matches nothing.
        var count = await _sessions.RevokeAsync(CurrentUser.Id, id, "Signed out from Account settings");
        return count == 1 ? Done("That session was signed out.") : Done("That session had already ended.", "info");
    }

    public async Task<IActionResult> OnPostRevokeOthersAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        var current = SessionService.GetSessionId(User);
        var count = await _sessions.RevokeAllAsync(CurrentUser.Id, "Signed out from Account settings", current);
        // Also ends any sign-in that isn't tracked as a session.
        await Users.UpdateSecurityStampAsync(CurrentUser);
        await SignIn.RefreshSignInAsync(CurrentUser);
        return Done(count == 0 ? "No other sessions were active. You're signed in only here."
            : count == 1 ? "Signed out 1 other session." : $"Signed out {count} other sessions.");
    }
}
