using System.Net;
using System.Text.Json;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Evalora.Tests;

// Resend delivery. No request leaves the test process: a stub handler
// stands in for api.resend.com.
public class ResendEmailTests
{
    private const string Key = "re_test_not_a_real_key";

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            return respond(request);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static ResendEmailSender Sender(StubHandler handler, ResendOptions? options = null) =>
        new(Options.Create(options ?? new ResendOptions { ApiKey = Key, From = "no-reply@school.example", ReplyTo = "office@school.example" }),
            new StubFactory(handler), NullLogger<ResendEmailSender>.Instance);

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Sends_one_authenticated_request_with_text_and_html()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "{\"id\":\"4ef9a417\"}"));

        var sent = await Sender(handler).SendAsync("teacher@school.example", "Reset your Evalora password",
            "Hello Mali,\n\nUse this link:\n\nhttps://evalora.example/Identity/Account/ResetPassword#uid=1&token=a%2Bb\n\nThanks");

        Assert.True(sent);
        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.resend.com/emails", request.RequestUri!.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal(Key, request.Headers.Authorization.Parameter);
        Assert.True(request.Headers.Contains("Idempotency-Key"));

        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("Evalora <no-reply@school.example>", json.GetProperty("from").GetString());
        Assert.Equal(["teacher@school.example"], json.GetProperty("to").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Reset your Evalora password", json.GetProperty("subject").GetString());
        Assert.Equal("office@school.example", json.GetProperty("reply_to").GetString());
        Assert.Contains("#uid=1&token=a%2Bb", json.GetProperty("text").GetString());
        Assert.Contains("<a href=\"https://evalora.example/Identity/Account/ResetPassword#uid=1&amp;token=a%2Bb\"",
            json.GetProperty("html").GetString());
    }

    [Fact]
    public async Task Rejected_messages_return_false_instead_of_throwing()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.Forbidden,
            "{\"statusCode\":403,\"name\":\"validation_error\",\"message\":\"The school.example domain is not verified.\"}"));

        Assert.False(await Sender(handler).SendAsync("a@school.example", "Subject", "Body"));
    }

    [Fact]
    public async Task Network_failures_return_false_instead_of_throwing()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));

        Assert.False(await Sender(handler).SendAsync("a@school.example", "Subject", "Body"));
    }

    [Fact]
    public async Task Sends_nothing_without_a_key_and_sender()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var sender = Sender(handler, new ResendOptions { From = "no-reply@school.example" });

        Assert.False(sender.IsConfigured);
        Assert.False(await sender.SendAsync("a@school.example", "Subject", "Body"));
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public void Html_version_escapes_markup()
    {
        var html = ResendEmailSender.ToHtml("Hello <b>Ann</b> & co\nline two\n\nhttps://x.example/a?b=1&c=2");

        Assert.Contains("Hello &lt;b&gt;Ann&lt;/b&gt; &amp; co<br>line two", html);
        Assert.Contains("<a href=\"https://x.example/a?b=1&amp;c=2\"", html);
        Assert.DoesNotContain("<b>", html);
    }
}

/// <summary>The application with Resend configured (no request is ever made in these tests).</summary>
public class ResendConfiguredFactory : EvaloraFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Email:Resend:ApiKey", "re_test_not_a_real_key");
        builder.UseSetting("Email:Resend:From", "no-reply@school.example");
    }
}

public class EmailProviderSelectionTests(ResendConfiguredFactory factory) : IClassFixture<ResendConfiguredFactory>
{
    [Fact]
    public void Resend_is_used_when_its_key_is_set()
    {
        using var scope = factory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IAppEmailSender>();

        Assert.IsType<ResendEmailSender>(sender);
        Assert.True(sender.IsConfigured);
        Assert.True(scope.ServiceProvider.GetRequiredService<AccountEmails>().CanSend);
    }
}

public class EmailOffTests(EvaloraFactory factory) : IClassFixture<EvaloraFactory>
{
    [Fact]
    public async Task Without_settings_email_is_off_and_no_test_is_sent()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<IAppEmailSender>();
            Assert.IsType<SmtpEmailSender>(sender);
            Assert.False(sender.IsConfigured);
        }

        var client = await TestStaff.SignInSuperAdminAsync(factory);
        var page = await client.GetStringAsync("/Admin/Settings");
        Assert.Contains("Not configured", page);
        Assert.Contains("Email__Resend__ApiKey", page);
        Assert.DoesNotContain("Send a test email", page);

        var response = await TestStaff.PostFormAsync(client, "/Admin/Settings", new(), "/Admin/Settings?handler=TestEmail");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}

public class TestEmailButtonTests(EmailEnabledFactory factory) : IClassFixture<EmailEnabledFactory>
{
    [Fact]
    public async Task Super_admin_can_send_a_test_email_to_themselves()
    {
        var client = await TestStaff.SignInSuperAdminAsync(factory);
        var page = await client.GetStringAsync("/Admin/Settings");
        Assert.Contains("Send a test email", page);

        var response = await TestStaff.PostFormAsync(client, "/Admin/Settings", new(), "/Admin/Settings?handler=TestEmail");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var message = factory.Email.Last("admin@example.test");
        Assert.Equal("Evalora test email", message.Subject);
    }

    [Fact]
    public async Task Admins_cannot_send_test_emails()
    {
        var admin = await TestStaff.CreateAsync(factory, "Plain Admin", "Admin");
        var client = await TestStaff.SignInAsync(factory, admin.UserName!);
        var before = factory.Email.Sent.Count;

        var response = await client.PostAsync("/Admin/Settings?handler=TestEmail", new FormUrlEncodedContent([]));

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest || TestStaff.IsAccessDenied(response));
        Assert.Equal(before, factory.Email.Sent.Count);
    }
}
