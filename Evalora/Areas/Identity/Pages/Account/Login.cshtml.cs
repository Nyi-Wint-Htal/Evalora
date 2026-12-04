#nullable disable

using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Evalora.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Areas.Identity.Pages.Account
{
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Evalora.Configuration.RateLimitPolicies.Login)]
    public class LoginModel : PageModel
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly ILogger<LoginModel> _logger;
        private readonly UserManager<ApplicationUser> _userManager;

        public LoginModel(
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            ILogger<LoginModel> logger)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _logger = logger;
        }

        [BindProperty]
        public InputModel Input { get; set; }

        public string ReturnUrl { get; set; }

        [TempData]
        public string ErrorMessage { get; set; }

        [TempData]
        public string StatusMessage { get; set; }

        public class InputModel
        {
            [Required(ErrorMessage = "Enter your username or email.")]
            [StringLength(256)]
            [Display(Name = "Username or email")]
            public string Login { get; set; }

            [Required(ErrorMessage = "Enter your password.")]
            [DataType(DataType.Password)]
            public string Password { get; set; }

            [Display(Name = "Keep me signed in on this device")]
            public bool RememberMe { get; set; }
        }

        public async Task OnGetAsync(string returnUrl = null)
        {
            if (!string.IsNullOrEmpty(ErrorMessage))
            {
                ModelState.AddModelError(string.Empty, ErrorMessage);
            }

            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            ReturnUrl = returnUrl ?? Url.Content("~/");
        }

        public async Task<IActionResult> OnPostAsync(string returnUrl = null)
        {
            returnUrl ??= Url.Content("~/");
            ReturnUrl = returnUrl;

            if (!ModelState.IsValid)
            {
                return Page();
            }

            var user = await FindUserAsync(Input.Login.Trim());
            if (user is null)
            {
                ModelState.AddModelError(string.Empty, "That username, email or password isn't right.");
                return Page();
            }

            // Counts failures towards lockout; only a correct password gets past here.
            var check = await _signInManager.CheckPasswordSignInAsync(user, Input.Password, lockoutOnFailure: true);
            if (check.IsLockedOut)
            {
                _logger.LogWarning("Account {UserId} locked out after failed sign-ins.", user.Id);
                return RedirectToPage("./Lockout");
            }
            if (!check.Succeeded)
            {
                ModelState.AddModelError(string.Empty, "That username, email or password isn't right.");
                return Page();
            }

            if (!user.IsActive)
            {
                ModelState.AddModelError(string.Empty,
                    "Your account has been deactivated. Please contact your administrator.");
                return Page();
            }

            await _signInManager.SignInWithClaimsAsync(user, Input.RememberMe,
                new[] { new Claim("amr", "pwd") });
            _logger.LogInformation("User {UserId} signed in.", user.Id);

            if (Url.IsLocalUrl(returnUrl) && returnUrl != "/" && returnUrl != "~/")
            {
                return LocalRedirect(returnUrl);
            }

            if (await _userManager.IsInRoleAsync(user, Roles.Admin))
            {
                return LocalRedirect("/Admin");
            }

            if (await _userManager.IsInRoleAsync(user, Roles.Teacher))
            {
                return LocalRedirect("/Teacher");
            }

            return LocalRedirect("/");
        }

        // An entry with '@' is tried as an email first; anything else is a username.
        private async Task<ApplicationUser> FindUserAsync(string login)
        {
            if (login.Contains('@'))
            {
                return await _userManager.FindByEmailAsync(login)
                       ?? await _userManager.FindByNameAsync(login);
            }

            return await _userManager.FindByNameAsync(login);
        }
    }
}
