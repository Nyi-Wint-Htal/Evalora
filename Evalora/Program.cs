using System.Threading.RateLimiting;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Evalora.Configuration;
using Evalora.Services.Accounts;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------
// Logging: structured JSON to stdout in hosted environments (Render
// captures stdout). Nothing is written to the container filesystem.
// ---------------------------------------------------------------------
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });
}

// ---------------------------------------------------------------------
// Database (PostgreSQL via Npgsql; Supabase in production)
// ---------------------------------------------------------------------
var connectionString = builder.Configuration
                           .GetConnectionString("EvaloraConnection")
                       ?? throw new InvalidOperationException(
                           "Connection string 'EvaloraConnection' was not found. " +
                           "Set the ConnectionStrings__EvaloraConnection environment variable.");

builder.Services.AddDbContext<EvaloraDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
        npgsql.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            EvaloraDbContext.Schema)));

builder.Services.Configure<AssessmentOptions>(
    builder.Configuration.GetSection(AssessmentOptions.SectionName));

builder.Services.AddScoped<AttemptAccessService>();
builder.Services.AddScoped<AttemptSubmissionService>();
builder.Services.AddScoped<AttemptReviewService>();
builder.Services.AddScoped<UnassignedSubmissions>();
builder.Services.AddScoped<StudentClassService>();

builder.Services.AddSingleton(TimeProvider.System);

// Accounts: optional email (Resend if its API key is set, else SMTP),
// server-side sessions, admin activity log.
builder.Services.Configure<SmtpOptions>(
    builder.Configuration.GetSection(SmtpOptions.SectionName));
builder.Services.Configure<ResendOptions>(
    builder.Configuration.GetSection(ResendOptions.SectionName));
builder.Services.AddHttpClient(ResendEmailSender.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Evalora/1.0");
});
builder.Services.AddSingleton<SmtpEmailSender>();
builder.Services.AddSingleton<ResendEmailSender>();
builder.Services.AddSingleton<IAppEmailSender>(sp =>
    sp.GetRequiredService<IOptions<ResendOptions>>().Value.IsConfigured
        ? sp.GetRequiredService<ResendEmailSender>()
        : sp.GetRequiredService<SmtpEmailSender>());
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<ActivityLog>();
builder.Services.AddScoped<QuestionDeletion>();
builder.Services.AddScoped<QuestionDraw>();
builder.Services.AddScoped<PassageService>();
builder.Services.AddScoped<AssessmentLifecycle>();
builder.Services.AddScoped<AccountEmails>();
builder.Services.AddScoped<StaffAccounts>();
builder.Services.AddScoped<Evalora.Services.Teaching.SchoolClock>();
builder.Services.AddScoped<Evalora.Services.Teaching.ClassSessionService>();
builder.Services.AddScoped<Evalora.Services.Onboarding.TourProgressService>();
builder.Services.AddScoped<Evalora.Services.Teaching.AttendanceReportService>();

// ---------------------------------------------------------------------
// Data Protection: keys persisted in PostgreSQL so authentication and
// antiforgery tokens survive Render restarts, spin-downs and redeploys.
// ---------------------------------------------------------------------
builder.Services.AddDataProtection()
    .SetApplicationName("Evalora")
    .PersistKeysToDbContext<EvaloraDbContext>();

// ---------------------------------------------------------------------
// ASP.NET Core Identity
// ---------------------------------------------------------------------
builder.Services
    .AddDefaultIdentity<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;

        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;

        // Slow down password guessing against Admin/Teacher accounts.
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

        // Sign-in accepts a username or an email address, so both must be unique.
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<EvaloraDbContext>();

var cookieSecurePolicy = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

// Reject authentication cookies belonging to inactive users.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.SameSite = SameSiteMode.Lax;

    // Every sign-in gets a server-side session ("ev_sid" claim) that can be
    // revoked from Account settings. A refresh of the current sign-in (after a
    // profile or password change) keeps the same session.
    options.Events.OnSigningIn = async context =>
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity ||
            identity.HasClaim(c => c.Type == SessionService.ClaimType))
        {
            return;
        }

        var userId = identity.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (userId is null)
        {
            return;
        }

        var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionService>();
        var current = context.HttpContext.User;
        var currentSid = SessionService.GetSessionId(current);
        Guid sid;
        if (currentSid is Guid existing &&
            current.FindFirstValue(ClaimTypes.NameIdentifier) == userId &&
            await sessions.IsActiveAsync(existing, userId))
        {
            sid = existing;
        }
        else
        {
            sid = await sessions.CreateAsync(userId, context.HttpContext,
                context.Properties.IsPersistent);
        }

        identity.AddClaim(new Claim(SessionService.ClaimType, sid.ToString()));
    };

    // On every request: the user must exist and be active, the cookie's
    // security stamp must match (password changes, resets and "sign out
    // everywhere" change it), and its session must not be revoked.
    options.Events.OnValidatePrincipal = async context =>
    {
        var services = context.HttpContext.RequestServices;
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var principal = context.Principal;

        async Task RejectAsync()
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }

        if (principal is null)
        {
            await RejectAsync();
            return;
        }

        var userId = userManager.GetUserId(principal);
        var user = userId is null ? null : await userManager.FindByIdAsync(userId);
        if (user is null || !user.IsActive)
        {
            await RejectAsync();
            return;
        }

        var stampClaimType = userManager.Options.ClaimsIdentity.SecurityStampClaimType;
        var cookieStamp = principal.FindFirstValue(stampClaimType);
        if (userManager.SupportsUserSecurityStamp &&
            !string.Equals(cookieStamp, await userManager.GetSecurityStampAsync(user), StringComparison.Ordinal))
        {
            await RejectAsync();
            return;
        }

        var sessions = services.GetRequiredService<SessionService>();
        var sid = SessionService.GetSessionId(principal);
        if (sid is null)
        {
            // A cookie issued before sessions existed: start tracking it.
            var newSid = await sessions.CreateAsync(user.Id, context.HttpContext,
                context.Properties.IsPersistent);
            var identity = new ClaimsIdentity(principal.Identity);
            identity.AddClaim(new Claim(SessionService.ClaimType, newSid.ToString()));
            context.ReplacePrincipal(new ClaimsPrincipal(identity));
            context.ShouldRenew = true;
            return;
        }

        if (!await sessions.IsActiveAsync(sid.Value, user.Id))
        {
            await RejectAsync();
        }
    };
});

// Single-use links (password reset, email change) expire after 24 hours.
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(24));

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

// ---------------------------------------------------------------------
// Reverse proxy: Render terminates TLS and forwards plain HTTP with
// X-Forwarded-For / X-Forwarded-Proto. Render's proxy addresses are not
// fixed, so the known-proxy lists are cleared. The app is only reachable
// through Render's proxy, which overwrites these headers.
// ---------------------------------------------------------------------
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// ---------------------------------------------------------------------
// Rate limiting (in memory; Render Free runs a single instance).
// Only POSTs are limited. Limits are per client IP and deliberately
// generous because a whole classroom may share one school IP address.
// ---------------------------------------------------------------------
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy(RateLimitPolicies.StudentStart, context =>
        HttpMethods.IsPost(context.Request.Method)
            ? RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = builder.Configuration.GetValue(
                        "RateLimiting:StudentStartPerMinute", 60),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                })
            : RateLimitPartition.GetNoLimiter("get"));

    options.AddPolicy(RateLimitPolicies.Login, context =>
        HttpMethods.IsPost(context.Request.Method)
            ? RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = builder.Configuration.GetValue(
                        "RateLimiting:LoginPerMinute", 10),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                })
            : RateLimitPartition.GetNoLimiter("get"));

    // Password reset requests, activation and username checks.
    options.AddPolicy(RateLimitPolicies.Account, context =>
        HttpMethods.IsPost(context.Request.Method) || context.Request.Query.ContainsKey("handler")
            ? RateLimitPartition.GetFixedWindowLimiter(
                "acct:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = builder.Configuration.GetValue(
                        "RateLimiting:AccountPerMinute", 20),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                })
            : RateLimitPartition.GetNoLimiter("get"));
});

// ---------------------------------------------------------------------
// Health checks. /healthz is a cheap liveness check for Render; it does
// not touch the database. /healthz/ready also checks the database and
// is intended for manual diagnostics only. Neither is a keep-alive.
// ---------------------------------------------------------------------
builder.Services.AddHealthChecks()
    .AddDbContextCheck<EvaloraDbContext>("database", tags: ["ready"]);

// Razor Pages
builder.Services.AddRazorPages();
builder.Services.AddHttpContextAccessor();

var app = builder.Build();

app.UseForwardedHeaders();

await IdentitySeeder.SeedAsync(
    app.Services,
    app.Configuration,
    app.Logger);

// Configure the HTTP request pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// Render already redirects HTTP to HTTPS at its edge. This is a second
// line of defence. Health checks are excluded because Render's internal
// health probe calls the container over plain HTTP.
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/healthz"),
    branch => branch.UseHttpsRedirection());

// Friendly page for empty error responses (such as NotFound()) to page
// navigations: GET requests that accept HTML. Autosave, submission and other
// script calls keep their plain status codes, and the original status code
// is kept on the response.
app.UseWhen(
    context => HttpMethods.IsGet(context.Request.Method)
        && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
        && !context.Request.Path.StartsWithSegments("/healthz"),
    branch => branch.UseStatusCodePagesWithReExecute("/status", "?code={0}"));

app.UseMiddleware<SecurityHeadersMiddleware>();

app.UseMiddleware<IdentityPageGuardMiddleware>();

app.UseStaticFiles();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/healthz", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/healthz/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapStaticAssets();
app.MapRazorPages()
    .WithStaticAssets();

app.Run();

// Exposed for integration tests (WebApplicationFactory<Program>).
public partial class Program;
