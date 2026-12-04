using Evalora.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Evalora.Areas.Identity.Pages.Account.Manage;

public class PreferencesModel : ManagePageModel
{
    public PreferencesModel(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn)
        : base(users, signIn) { }

    [BindProperty] public string Theme { get; set; } = ThemePreferences.System;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        Theme = CurrentUser.ThemePreference;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadUserAsync()) return Challenge();
        if (!ThemePreferences.IsValid(Theme))
        {
            ModelState.AddModelError(nameof(Theme), "Choose light, dark or match device.");
            return Page();
        }
        CurrentUser.ThemePreference = Theme;
        await Users.UpdateAsync(CurrentUser);
        return Done("Preferences saved. Your theme now follows you to every device you sign in on.");
    }

    /// <summary>Saves the theme picked from the top bar (fetch request; antiforgery token in a header).</summary>
    public async Task<IActionResult> OnPostThemeAsync(string? theme)
    {
        if (!await LoadUserAsync()) return Unauthorized();
        if (!ThemePreferences.IsValid(theme)) return BadRequest();
        if (CurrentUser.ThemePreference != theme)
        {
            CurrentUser.ThemePreference = theme!;
            await Users.UpdateAsync(CurrentUser);
        }
        return new NoContentResult();
    }
}
