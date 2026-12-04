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
        string[] roles = { Roles.SuperAdmin, Roles.Admin, Roles.Teacher };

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
            await EnsureSuperAdminAsync(userManager, configuration, logger);
            await AssignUsernamesAsync(userManager, logger);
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
    
        await EnsureSuperAdminAsync(userManager, configuration, logger);
        await AssignUsernamesAsync(userManager, logger);
    }

    /// <summary>
    /// Accounts created before V4 used their email address as the username.
    /// Give each a separate username based on the display name. Sign-in by
    /// email keeps working, and the security stamp is left alone so nobody is
    /// signed out. Runs only for usernames that still equal the email.
    /// </summary>
    private static async Task AssignUsernamesAsync(UserManager<ApplicationUser> userManager, ILogger logger)
    {
        var legacy = userManager.Users
            .Where(u => u.NormalizedUserName != null && u.NormalizedUserName == u.NormalizedEmail)
            .ToList();
        var changed = 0;
        foreach (var user in legacy)
        {
            var seed = string.IsNullOrWhiteSpace(user.FullName) ? user.Email! : user.FullName;
            var username = await Evalora.Services.Accounts.UsernameRules.SuggestAsync(userManager, seed);
            user.UserName = username;
            user.NormalizedUserName = userManager.NormalizeName(username);
            var result = await userManager.UpdateAsync(user);
            if (result.Succeeded) changed++;
            else logger.LogWarning("Could not assign a username to account {UserId}.", user.Id);
        }
        if (changed > 0) logger.LogInformation("Assigned usernames to {Count} accounts that used their email as username.", changed);
    }

    /// <summary>
    /// Makes sure exactly one account can manage administrators. Runs only
    /// while no Super Admin exists, so an existing Super Admin is never
    /// replaced and nobody is promoted later by accident. The account is
    /// chosen, in order: SuperAdmin:Email (must already be an Admin), the
    /// InitialAdmin account, or the only Admin if there is exactly one.
    /// </summary>
    private static async Task EnsureSuperAdminAsync(
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration,
        ILogger logger)
    {
        if ((await userManager.GetUsersInRoleAsync(Roles.SuperAdmin)).Count > 0)
        {
            return;
        }

        ApplicationUser? candidate = null;
        string source = string.Empty;

        foreach (var (key, label) in new[] { ("SuperAdmin:Email", "SuperAdmin:Email"), ("InitialAdmin:Email", "InitialAdmin:Email") })
        {
            var email = configuration[key];
            if (string.IsNullOrWhiteSpace(email)) continue;
            var user = await userManager.FindByEmailAsync(email);
            if (user is not null && user.IsActive && await userManager.IsInRoleAsync(user, Roles.Admin))
            {
                candidate = user;
                source = label;
                break;
            }
        }

        if (candidate is null)
        {
            var admins = (await userManager.GetUsersInRoleAsync(Roles.Admin))
                .Where(a => a.IsActive)
                .ToList();
            if (admins.Count == 1)
            {
                candidate = admins[0];
                source = "the only active Admin";
            }
            else
            {
                logger.LogWarning(
                    "No Super Admin exists and one could not be chosen safely ({Count} active Admins). " +
                    "Set SuperAdmin__Email to an existing Admin's email address and restart.",
                    admins.Count);
                return;
            }
        }

        var result = await userManager.AddToRoleAsync(candidate, Roles.SuperAdmin);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "Failed to assign the Super Admin role: " +
                string.Join(", ", result.Errors.Select(e => e.Description)));
        }

        logger.LogWarning("Super Admin role assigned to account {UserId} ({Source}).", candidate.Id, source);
    }
}
