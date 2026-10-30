using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Evalora.Configuration;
using Microsoft.AspNetCore.Authentication;

var builder = WebApplication.CreateBuilder(args);

// Database connection
var connectionString = builder.Configuration
                           .GetConnectionString("EvaloraConnection")
                       ?? throw new InvalidOperationException(
                           "Connection string 'EvaloraConnection' was not found.");

builder.Services.AddDbContext<EvaloraDbContext>(options =>
    options.UseMySQL(connectionString));

// ASP.NET Core Identity
builder.Services
    .AddDefaultIdentity<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;

        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<EvaloraDbContext>();

// Reject authentication cookies belonging to inactive users.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Events.OnValidatePrincipal = async context =>
    {
        var userManager = context.HttpContext.RequestServices
            .GetRequiredService<UserManager<ApplicationUser>>();

        var principal = context.Principal;

        if (principal is null)
        {
            context.RejectPrincipal();

            await context.HttpContext.SignOutAsync(
                IdentityConstants.ApplicationScheme);

            return;
        }

        var userId = userManager.GetUserId(principal);

        var user = userId is null
            ? null
            : await userManager.FindByIdAsync(userId);

        if (user is null || !user.IsActive)
        {
            context.RejectPrincipal();

            await context.HttpContext.SignOutAsync(
                IdentityConstants.ApplicationScheme);
        }
    };
});
// Razor Pages
builder.Services.AddRazorPages();

var app = builder.Build();

await IdentitySeeder.SeedAsync(
    app.Services,
    app.Configuration);

// Configure the HTTP request pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}
app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
    .WithStaticAssets();

app.Run();