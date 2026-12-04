namespace Evalora.Configuration;

/// <summary>
/// The default Identity UI package ships pages Evalora does not use
/// (self-registration, two-factor set-up, external logins, personal data
/// download and account deletion). Only the pages below are reachable;
/// every other /Identity path returns 404.
/// </summary>
public sealed class IdentityPageGuardMiddleware
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "/Identity/Account/Login",
        "/Identity/Account/Logout",
        "/Identity/Account/AccessDenied",
        "/Identity/Account/Lockout",
        "/Identity/Account/ForgotPassword",
        "/Identity/Account/ResetPassword",
        "/Identity/Account/ConfirmEmailChange",
        "/Identity/Account/Activate",
        "/Identity/Account/Manage",
        "/Identity/Account/Manage/Index",
        "/Identity/Account/Manage/Email",
        "/Identity/Account/Manage/Security",
        "/Identity/Account/Manage/Preferences",
        "/Identity/Account/Manage/Notifications",
        "/Identity/Account/Manage/Sessions",
    };

    private readonly RequestDelegate _next;

    public IdentityPageGuardMiddleware(RequestDelegate next) => _next = next;

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/Identity", StringComparison.OrdinalIgnoreCase))
        {
            var value = path.Value!.TrimEnd('/');
            if (!Allowed.Contains(value))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }
        }
        return _next(context);
    }
}
