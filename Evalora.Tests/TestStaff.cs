using System.Collections.Concurrent;
using System.Net;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Staff accounts and signed-in clients for integration tests (synthetic data only).</summary>
public static class TestStaff
{
    public const string Password = "StaffPass123";

    public static async Task<ApplicationUser> CreateAsync(EvaloraFactory factory, string name, params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var id = Guid.NewGuid().ToString("N")[..10];
        var user = new ApplicationUser
        {
            UserName = "u" + id,
            Email = $"staff-{id}@example.test",
            EmailConfirmed = true,
            FullName = name,
            IsActive = true
        };
        var created = await users.CreateAsync(user, Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        foreach (var role in roles) Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    public static HttpClient NewClient(EvaloraFactory factory) => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri("https://localhost")
    });

    public static async Task<HttpClient> SignInAsync(EvaloraFactory factory, string login, string password = Password)
    {
        var client = NewClient(factory);
        var response = await PostFormAsync(client, "/Identity/Account/Login", new()
        {
            ["Input.Login"] = login,
            ["Input.Password"] = password
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    public static Task<HttpClient> SignInSuperAdminAsync(EvaloraFactory factory) =>
        SignInAsync(factory, "admin@example.test", "TestAdmin123");

    /// <summary>Loads <paramref name="pageUrl"/> for its antiforgery token, then posts the form.</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string pageUrl, Dictionary<string, string> fields, string? postUrl = null)
    {
        var page = await client.GetAsync(pageUrl);
        Assert.True(page.StatusCode == HttpStatusCode.OK, $"GET {pageUrl} returned {(int)page.StatusCode}");
        fields["__RequestVerificationToken"] = ExtractToken(await page.Content.ReadAsStringAsync());
        return await client.PostAsync(postUrl ?? pageUrl, new FormUrlEncodedContent(fields));
    }

    public static bool IsAccessDenied(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Forbidden ||
        (response.StatusCode == HttpStatusCode.Redirect &&
         response.Headers.Location!.OriginalString.Contains("/Identity/Account/AccessDenied"));

    public static bool IsSignInRedirect(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Redirect &&
        response.Headers.Location!.OriginalString.Contains("/Identity/Account/Login");

    /// <summary>Reads key=value pairs from a link's fragment (#uid=..&amp;token=..).</summary>
    public static Dictionary<string, string> Fragment(string url) =>
        url[(url.IndexOf('#') + 1)..].Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
}

/// <summary>Captures outgoing email instead of sending it.</summary>
public sealed class FakeEmailSender : IAppEmailSender
{
    public record Message(string To, string Subject, string Body);

    public ConcurrentQueue<Message> Sent { get; } = new();
    public bool IsConfigured => true;

    public Task<bool> SendAsync(string to, string subject, string textBody, CancellationToken cancellationToken = default)
    {
        Sent.Enqueue(new Message(to, subject, textBody));
        return Task.FromResult(true);
    }

    public Message Last(string to) => Sent.Last(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase));

    public static string LinkIn(Message message) =>
        message.Body.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("https://", StringComparison.Ordinal));
}

/// <summary>The application with email delivery switched on (captured by <see cref="FakeEmailSender"/>).</summary>
public class EmailEnabledFactory : EvaloraFactory
{
    public FakeEmailSender Email { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAppEmailSender>();
            services.AddSingleton<IAppEmailSender>(Email);
        });
    }
}
