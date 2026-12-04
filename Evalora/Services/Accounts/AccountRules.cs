using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Evalora.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services.Accounts;

public static partial class UsernameRules
{
    public const int MinLength = 3;
    public const int MaxLength = 32;
    public const string Hint = "3–32 characters: letters, numbers, dots, hyphens and underscores. Start with a letter or number.";

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{2,31}$")]
    private static partial Regex Pattern();

    /// <summary>Validates the format. Legacy usernames equal to the user's own email are allowed unchanged.</summary>
    public static string? FormatError(string? username, string? ownEmail = null)
    {
        if (string.IsNullOrWhiteSpace(username)) return "Enter a username.";
        username = username.Trim();
        if (ownEmail != null && string.Equals(username, ownEmail, StringComparison.OrdinalIgnoreCase)) return null;
        if (!Pattern().IsMatch(username)) return Hint;
        return null;
    }

    /// <summary>
    /// Checks the username is not taken by another account, either as a
    /// username or as an email address (sign-in accepts both).
    /// </summary>
    public static async Task<bool> IsAvailableAsync(UserManager<ApplicationUser> users, string username, string? exceptUserId = null)
    {
        var normalized = users.NormalizeName(username.Trim());
        var normalizedEmail = users.NormalizeEmail(username.Trim());
        return !await users.Users.AnyAsync(u =>
            u.Id != exceptUserId &&
            (u.NormalizedUserName == normalized || u.NormalizedEmail == normalizedEmail));
    }

    /// <summary>Suggests a free username from a display name or email, e.g. "ananya.s".</summary>
    public static async Task<string> SuggestAsync(UserManager<ApplicationUser> users, string seed)
    {
        var local = seed.Contains('@') ? seed[..seed.IndexOf('@')] : seed;
        var cleaned = new StringBuilder();
        foreach (var c in local.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') cleaned.Append(c);
            else if (char.IsWhiteSpace(c)) cleaned.Append('.');
        }
        var baseName = cleaned.ToString().Trim('.', '-', '_');
        if (baseName.Length < MinLength) baseName = (baseName + "user").PadRight(MinLength, '0');
        if (baseName.Length > MaxLength - 3) baseName = baseName[..(MaxLength - 3)];
        if (!char.IsAsciiLetterOrDigit(baseName[0])) baseName = "u" + baseName[1..];

        var candidate = baseName;
        for (var i = 2; !await IsAvailableAsync(users, candidate); i++)
        {
            candidate = baseName + i;
        }
        return candidate;
    }
}

public static class PhoneRules
{
    private static readonly Regex Allowed = new(@"^\+?[0-9 ()\-.]{6,24}$", RegexOptions.Compiled);

    public static string? Normalize(string? phone) =>
        string.IsNullOrWhiteSpace(phone) ? null : Regex.Replace(phone.Trim(), @"\s+", " ");

    public static bool IsValid(string? phone) =>
        phone is null || (Allowed.IsMatch(phone) && phone.Count(char.IsAsciiDigit) >= 6);
}

/// <summary>Random single-use tokens. Only the SHA-256 hash is stored.</summary>
public static class AccountTokens
{
    public static string Create() =>
        Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
