using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

public class NotificationsModel : ManagePageModel
{
    private readonly AccountEmails _emails;

    public NotificationsModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AccountEmails emails)
        : base(users, signIn) => _emails = emails;

    public bool CanSend => _emails.CanSend;
    public bool IsTeacher { get; private set; }

    [BindProperty] public bool AccountEmails { get; set; }
    [BindProperty] public bool AssessmentEmails { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        IsTeacher = User.IsInRole(Roles.Teacher);
        AccountEmails = CurrentUser.NotifyAccountEmails;
        AssessmentEmails = CurrentUser.NotifyAssessmentEmails;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (!CanSend) return Done("Email delivery isn't set up, so there's nothing to change yet.", "info");

        CurrentUser.NotifyAccountEmails = AccountEmails;
        if (User.IsInRole(Roles.Teacher)) CurrentUser.NotifyAssessmentEmails = AssessmentEmails;
        await Users.UpdateAsync(CurrentUser);
        return Done("Notification settings saved.");
    }
}
