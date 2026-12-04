#nullable disable

using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Areas.Identity.Pages.Account
{
    public class LogoutModel : PageModel
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly SessionService _sessions;
        private readonly ILogger<LogoutModel> _logger;

        public LogoutModel(SignInManager<ApplicationUser> signInManager, SessionService sessions, ILogger<LogoutModel> logger)
        {
            _signInManager = signInManager;
            _sessions = sessions;
            _logger = logger;
        }

        public async Task<IActionResult> OnPost(string returnUrl = null)
        {
            // End this browser's server-side session so the cookie cannot be reused.
            var userId = _signInManager.UserManager.GetUserId(User);
            if (userId != null && SessionService.GetSessionId(User) is Guid sid)
            {
                await _sessions.RevokeAsync(userId, sid, "Signed out");
            }

            await _signInManager.SignOutAsync();
            _logger.LogInformation("User signed out.");
            if (returnUrl != null && Url.IsLocalUrl(returnUrl))
            {
                return LocalRedirect(returnUrl);
            }

            // A redirect so the browser makes a new request without the cookie.
            return RedirectToPage();
        }
    }
}
