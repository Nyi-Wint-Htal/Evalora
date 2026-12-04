using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

/// <summary>Shared plumbing for the Account settings pages. Every page acts only on the signed-in user.</summary>
[Authorize]
public abstract class ManagePageModel : PageModel
{
    protected ManagePageModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn)
    {
        Users = users;
        SignIn = signIn;
    }

    protected UserManager<ApplicationUser> Users { get; }
    protected SignInManager<ApplicationUser> SignIn { get; }

    public ApplicationUser CurrentUser { get; private set; } = null!;

    [TempData] public string? StatusMessage { get; set; }
    [TempData] public string? StatusKind { get; set; }

    protected async Task<bool> LoadUserAsync()
    {
        var user = await Users.GetUserAsync(User);
        if (user is null) return false;
        CurrentUser = user;
        return true;
    }

    protected IActionResult Done(string message, string kind = "success")
    {
        StatusMessage = message;
        StatusKind = kind;
        return RedirectToPage();
    }

    protected void AddErrors(IdentityResult result, string key = "")
    {
        foreach (var error in result.Errors) ModelState.AddModelError(key, error.Description);
    }

    /// <summary>Checks the current password, counting failures towards lockout.</summary>
    protected async Task<bool> VerifyPasswordAsync(string? password, string field)
    {
        if (string.IsNullOrEmpty(password))
        {
            ModelState.AddModelError(field, "Enter your current password.");
            return false;
        }
        var check = await SignIn.CheckPasswordSignInAsync(CurrentUser, password, lockoutOnFailure: true);
        if (check.Succeeded) return true;
        ModelState.AddModelError(field, check.IsLockedOut
            ? "Too many wrong attempts. Your account is locked for 15 minutes."
            : "That password isn't right.");
        return false;
    }
}
