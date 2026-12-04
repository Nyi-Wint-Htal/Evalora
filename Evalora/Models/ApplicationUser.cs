using Microsoft.AspNetCore.Identity;

namespace Evalora.Models;

public class ApplicationUser : IdentityUser
{
    /// <summary>Display name shown across the app.</summary>
    public string FullName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>"system", "light" or "dark". Applied on every device the user signs in on.</summary>
    public string ThemePreference { get; set; } = ThemePreferences.System;

    /// <summary>Email about the user's own account (password, email or username changes).</summary>
    public bool NotifyAccountEmails { get; set; } = true;

    /// <summary>Email when a new assessment is published (teachers).</summary>
    public bool NotifyAssessmentEmails { get; set; } = true;

    /// <summary>New address awaiting verification. The current Email is unchanged until verified.</summary>
    public string? PendingEmail { get; set; }

    public DateTime? PendingEmailRequestedAt { get; set; }
}

public static class ThemePreferences
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    public static bool IsValid(string? value) => value is System or Light or Dark;
}

public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Teacher = "Teacher";
}
