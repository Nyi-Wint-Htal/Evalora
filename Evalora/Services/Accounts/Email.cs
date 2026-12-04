using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Evalora.Services.Accounts;

/// <summary>
/// SMTP settings (section "Email:Smtp"). Email is optional: when Host or
/// From is missing, features that depend on email say so and offer a
/// manual alternative instead of pretending a message was sent.
/// </summary>
public class SmtpOptions
{
    public const string SectionName = "Email:Smtp";

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool EnableSsl { get; set; } = true;
    public string? From { get; set; }
    public string FromName { get; set; } = "Evalora";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);
}

public interface IAppEmailSender
{
    bool IsConfigured { get; }

    /// <summary>Name of the delivery service, shown to the Super Admin.</summary>
    string Provider => "Email";

    /// <summary>Returns false if the message could not be handed to the mail server.</summary>
    Task<bool> SendAsync(string to, string subject, string textBody, CancellationToken cancellationToken = default);
}

public sealed class SmtpEmailSender : IAppEmailSender
{
    private readonly SmtpOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(IOptions<SmtpOptions> options, ILogger<SmtpEmailSender> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    public string Provider => "SMTP";

    public async Task<bool> SendAsync(string to, string subject, string textBody, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return false;
        }

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(_options.From!, _options.FromName),
                Subject = subject,
                Body = textBody,
                IsBodyHtml = false
            };
            message.To.Add(new MailAddress(to));

            using var client = new SmtpClient(_options.Host, _options.Port)
            {
                EnableSsl = _options.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network
            };
            if (!string.IsNullOrEmpty(_options.Username))
            {
                client.Credentials = new NetworkCredential(_options.Username, _options.Password);
            }

            await client.SendMailAsync(message, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
        {
            // Never log the body: it may contain a single-use link.
            _logger.LogWarning(ex, "Email delivery failed for message \"{Subject}\".", subject);
            return false;
        }
    }
}
