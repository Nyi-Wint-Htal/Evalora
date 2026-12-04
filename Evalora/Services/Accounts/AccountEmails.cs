using Evalora.Models;

namespace Evalora.Services.Accounts;

/// <summary>
/// Builds single-use account links and sends account email when SMTP is
/// configured. Tokens are placed in the URL fragment (after '#'), which
/// browsers never send to servers, so they stay out of server and proxy
/// logs and cannot be consumed by link previews; the page posts them.
/// </summary>
public class AccountEmails
{
    private readonly IAppEmailSender _sender;
    private readonly IConfiguration _configuration;
    private readonly IHttpContextAccessor _http;

    public AccountEmails(IAppEmailSender sender, IConfiguration configuration, IHttpContextAccessor http)
    {
        _sender = sender;
        _configuration = configuration;
        _http = http;
    }

    public bool CanSend => _sender.IsConfigured;

    public string BaseUrl
    {
        get
        {
            var configured = _configuration["App:PublicUrl"];
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.TrimEnd('/');
            }
            var request = _http.HttpContext!.Request;
            return $"{request.Scheme}://{request.Host}{request.PathBase}";
        }
    }

    public string Link(string path, params (string Key, string Value)[] fragment) =>
        BaseUrl + path + "#" + string.Join("&",
            fragment.Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value)}"));

    public string PasswordResetLink(string userId, string token) =>
        Link("/Identity/Account/ResetPassword", ("uid", userId), ("token", token));

    public string EmailChangeLink(string userId, string newEmail, string token) =>
        Link("/Identity/Account/ConfirmEmailChange", ("uid", userId), ("email", newEmail), ("token", token));

    public string ActivationLink(string token) =>
        Link("/Identity/Account/Activate", ("token", token));

    public Task<bool> SendPasswordResetAsync(ApplicationUser user, string link) =>
        _sender.SendAsync(user.Email!, "Reset your Evalora password",
            $"Hello {user.FullName},\n\n" +
            "Use this link to choose a new Evalora password. It works once and expires in 24 hours.\n\n" +
            $"{link}\n\n" +
            "If you didn't ask for this, you can ignore this email. Your password has not changed.");

    public Task<bool> SendEmailChangeAsync(ApplicationUser user, string newEmail, string link) =>
        _sender.SendAsync(newEmail, "Confirm your new Evalora email address",
            $"Hello {user.FullName},\n\n" +
            "Confirm this address to make it the email for your Evalora account. " +
            "The link works once and expires in 24 hours.\n\n" +
            $"{link}\n\n" +
            "If you didn't ask for this, ignore this email and nothing will change.");

    public Task<bool> SendInvitationAsync(string email, string fullName, string role, string link, DateTime expiresAt, string invitedBy) =>
        _sender.SendAsync(email, "You're invited to Evalora",
            $"Hello {fullName},\n\n" +
            $"{invitedBy} has invited you to Evalora as {(role == Roles.Teacher ? "a teacher" : "an administrator")}. " +
            "Use this link to choose your username and password. " +
            $"It works once and expires on {expiresAt:d MMMM yyyy} (UTC).\n\n" +
            $"{link}\n\n" +
            "If you weren't expecting this invitation, you can ignore this email.");

    /// <summary>Security notice to the account's current address, if the user wants account email.</summary>
    public Task<bool> NotifyAccountChangeAsync(ApplicationUser user, string change, string? toAddress = null)
    {
        if (!CanSend || !user.NotifyAccountEmails || string.IsNullOrEmpty(toAddress ?? user.Email))
        {
            return Task.FromResult(false);
        }
        return _sender.SendAsync(toAddress ?? user.Email!, "Your Evalora account was changed",
            $"Hello {user.FullName},\n\n" +
            $"{change}\n\n" +
            "If this was you, there's nothing else to do. If it wasn't, reset your password " +
            "and contact your administrator.");
    }

    public Task<bool> NotifyAssessmentPublishedAsync(ApplicationUser teacher, string assessmentTitle)
    {
        if (!CanSend || !teacher.NotifyAssessmentEmails || !teacher.IsActive || string.IsNullOrEmpty(teacher.Email))
        {
            return Task.FromResult(false);
        }
        return _sender.SendAsync(teacher.Email, $"New assessment available: {assessmentTitle}",
            $"Hello {teacher.FullName},\n\n" +
            $"A new assessment, \"{assessmentTitle}\", has been published. " +
            "You can add it to your workspace and share a student link from the assessment library.\n\n" +
            BaseUrl + "/Teacher");
    }
}
