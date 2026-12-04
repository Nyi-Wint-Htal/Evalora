using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Evalora.Services.Accounts;

/// <summary>
/// Resend settings (section "Email:Resend"). The API key is a secret: set it
/// as the environment variable Email__Resend__ApiKey, never in a file.
/// From must be an address on a domain verified in Resend.
/// </summary>
public class ResendOptions
{
    public const string SectionName = "Email:Resend";

    public string? ApiKey { get; set; }
    public string? From { get; set; }
    public string FromName { get; set; } = "Evalora";
    public string? ReplyTo { get; set; }
    public string BaseUrl { get; set; } = "https://api.resend.com/";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(From);
}

/// <summary>Sends email through the Resend HTTP API (https://resend.com/docs/api-reference/emails/send-email).</summary>
public sealed partial class ResendEmailSender : IAppEmailSender
{
    public const string HttpClientName = "resend";

    private readonly ResendOptions _options;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger<ResendEmailSender> _logger;

    public ResendEmailSender(IOptions<ResendOptions> options, IHttpClientFactory clients, ILogger<ResendEmailSender> logger)
    {
        _options = options.Value;
        _clients = clients;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    public string Provider => "Resend";

    public async Task<bool> SendAsync(string to, string subject, string textBody, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return false;
        }

        var payload = new Payload(
            From: string.IsNullOrWhiteSpace(_options.FromName) ? _options.From! : $"{_options.FromName} <{_options.From}>",
            To: [to],
            Subject: subject,
            Text: textBody,
            Html: ToHtml(textBody),
            ReplyTo: string.IsNullOrWhiteSpace(_options.ReplyTo) ? null : _options.ReplyTo);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.BaseUrl), "emails"))
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            // A retried request with the same key is not sent twice.
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

            var client = _clients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            // Resend's error JSON names the problem (e.g. an unverified domain).
            // It never echoes the message body, so it is safe to log.
            var error = await ReadErrorAsync(response, cancellationToken);
            _logger.LogWarning("Resend rejected message \"{Subject}\": {Status} {Error}",
                subject, (int)response.StatusCode, error);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Never log the body: it may contain a single-use link.
            _logger.LogWarning(ex, "Email delivery through Resend failed for message \"{Subject}\".", subject);
            return false;
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorBody>(cancellationToken);
            return error is null ? "" : $"{error.Name}: {error.Message}";
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or HttpRequestException)
        {
            return "";
        }
    }

    /// <summary>A simple HTML version of a plain-text message: paragraphs, line breaks and clickable links.</summary>
    public static string ToHtml(string text)
    {
        var html = new StringBuilder();
        html.Append("<div style=\"font-family:-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;font-size:15px;line-height:1.55;color:#1f1d1a;max-width:560px\">");
        foreach (var paragraph in Regex.Split(text.Replace("\r\n", "\n").Trim(), "\n{2,}"))
        {
            var lines = paragraph.Split('\n').Select(line => LinkRegex().Replace(WebUtility.HtmlEncode(line), m =>
                $"<a href=\"{m.Value}\" style=\"color:#2f4bd6;word-break:break-all\">{m.Value}</a>"));
            html.Append("<p style=\"margin:0 0 14px\">").Append(string.Join("<br>", lines)).Append("</p>");
        }
        html.Append("</div>");
        return html.ToString();
    }

    // Runs on HTML-encoded text, so '&' in a URL appears as "&amp;" and stays valid in the href.
    [GeneratedRegex("https://[^\\s<\"]+")]
    private static partial Regex LinkRegex();

    private sealed record Payload(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("reply_to"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReplyTo);

    private sealed record ErrorBody(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("message")] string? Message);
}
