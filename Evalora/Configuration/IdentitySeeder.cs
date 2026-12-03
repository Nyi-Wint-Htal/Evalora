using Evalora.Models;
using Microsoft.AspNetCore.Identity;

namespace Evalora.Configuration;

public static class IdentitySeeder
{
    public static async Task SeedAsync(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger logger)
    {
        using var scope = serviceProvider.CreateScope();

        var roleManager = scope.ServiceProvider
            .GetRequiredService<RoleManager<IdentityRole>>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        // Create roles if they do not exist.
        string[] roles = { "Admin", "Teacher" };

        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(
                    new IdentityRole(role));

                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to create role '{role}': " +
                        string.Join(", ",
                            result.Errors.Select(e => e.Description)));
                }
            }
        }

        // Read initial Admin settings.
        var adminEmail = configuration["InitialAdmin:Email"];
        var adminFullName = configuration["InitialAdmin:FullName"];
        var adminPassword = configuration["InitialAdmin:Password"];

        if (string.IsNullOrWhiteSpace(adminEmail))
        {
            // Normal after the first deployment: the bootstrap settings are
            // removed once the Admin account exists.
            logger.LogInformation(
                "InitialAdmin is not configured; skipping Admin bootstrap.");
            return;
        }

        // Create the initial Admin only if the email does not exist.
        var existingAdmin = await userManager.FindByEmailAsync(adminEmail);

        if (existingAdmin is null)
        {
            if (string.IsNullOrWhiteSpace(adminFullName) ||
                string.IsNullOrWhiteSpace(adminPassword))
            {
                logger.LogWarning(
                    "InitialAdmin:Email is set but no Admin account exists, and " +
                    "InitialAdmin:FullName or InitialAdmin:Password is missing. " +
                    "No Admin account was created.");
                return;
            }

            var admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = adminFullName,
                EmailConfirmed = true
            };

            var createResult = await userManager.CreateAsync(
                admin,
                adminPassword);

            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Failed to create the initial Admin account: " +
                    string.Join(", ",
                        createResult.Errors.Select(e => e.Description)));
            }

            existingAdmin = admin;

            logger.LogWarning(
                "Initial Admin account created. Remove InitialAdmin__Password " +
                "from the hosting environment and change the password in the app.");
        }

        // Ensure the configured Admin account has the Admin role.
        if (!await userManager.IsInRoleAsync(existingAdmin, "Admin"))
        {
            var roleResult = await userManager.AddToRoleAsync(
                existingAdmin,
                "Admin");

            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Failed to assign the Admin role: " +
                    string.Join(", ",
                        roleResult.Errors.Select(e => e.Description)));
            }
        }
    }
}