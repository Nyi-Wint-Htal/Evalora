using System.Security.Cryptography;
using System.Text;
using Evalora.Models;
using Microsoft.AspNetCore.DataProtection;

namespace Evalora.Services;

// Binds a student attempt to the browser that started (or resumed) it.
//
// * A 256-bit random access token is issued per attempt. Only its SHA-256
//   hash is stored in the database; the token lives in an HttpOnly cookie.
// * A short resume code lets the student continue on another device.
//   Only its hash is stored. The plain code travels inside the same
//   (Data-Protection-encrypted) cookie so the original browser can keep
//   showing it to the student.
public class AttemptAccessService
{
    // Unambiguous characters: no 0/O, 1/I/L.
    private const string ResumeCodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int ResumeCodeLength = 8;
    private const string CookiePrefix = "evalora_attempt_";

    private readonly IDataProtector _protector;
    private readonly IWebHostEnvironment _environment;

    public AttemptAccessService(
        IDataProtectionProvider dataProtectionProvider,
        IWebHostEnvironment environment)
    {
        _protector = dataProtectionProvider.CreateProtector("Evalora.AttemptAccess.v1");
        _environment = environment;
    }

    public record AttemptCredentials(string AccessToken, string ResumeCode);

    public static string GenerateAccessToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string GenerateResumeCode()
    {
        var chars = new char[ResumeCodeLength];

        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = ResumeCodeAlphabet[
                RandomNumberGenerator.GetInt32(ResumeCodeAlphabet.Length)];
        }

        return new string(chars);
    }

    // Shows the code as XXXX-XXXX for readability.
    public static string FormatResumeCode(string code) =>
        code.Length == ResumeCodeLength
            ? $"{code[..4]}-{code[4..]}"
            : code;

    // Accepts lower case, spaces and dashes.
    public static string NormalizeResumeCode(string? input) =>
        new string((input ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray());

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static bool HashMatches(string value, string expectedHash)
    {
        if (string.IsNullOrEmpty(expectedHash))
            return false;

        var actual = Encoding.ASCII.GetBytes(Hash(value));
        var expected = Encoding.ASCII.GetBytes(expectedHash.ToUpperInvariant());

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    // Creates fresh credentials and stores their hashes on the attempt.
    public AttemptCredentials IssueNewCredentials(TestAttempt attempt)
    {
        var credentials = new AttemptCredentials(
            GenerateAccessToken(),
            GenerateResumeCode());

        attempt.AccessTokenHash = Hash(credentials.AccessToken);
        attempt.ResumeCodeHash = Hash(credentials.ResumeCode);
        attempt.FailedResumeAttempts = 0;

        return credentials;
    }

    // Rotates only the browser token (used when resuming on another
    // device with a valid code). The previous browser loses access.
    public AttemptCredentials RotateAccessToken(TestAttempt attempt, string resumeCode)
    {
        var credentials = new AttemptCredentials(GenerateAccessToken(), resumeCode);

        attempt.AccessTokenHash = Hash(credentials.AccessToken);
        attempt.FailedResumeAttempts = 0;

        return credentials;
    }

    public void WriteCookie(
        HttpResponse response,
        TestAttempt attempt,
        AttemptCredentials credentials)
    {
        var payload = _protector.Protect(
            $"{credentials.AccessToken}|{credentials.ResumeCode}");

        response.Cookies.Append(
            CookieName(attempt.AttemptPublicId),
            payload,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = !_environment.IsDevelopment(),
                SameSite = SameSiteMode.Strict,
                Path = "/Assessments",
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(14)
            });
    }

    public AttemptCredentials? ReadCookie(HttpRequest request, Guid attemptPublicId)
    {
        if (!request.Cookies.TryGetValue(CookieName(attemptPublicId), out var raw) ||
            string.IsNullOrEmpty(raw))
        {
            return null;
        }

        try
        {
            var parts = _protector.Unprotect(raw).Split('|', 2);

            return parts.Length == 2
                ? new AttemptCredentials(parts[0], parts[1])
                : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Tampered cookie or unknown key.
            return null;
        }
    }

    // True when the request carries a valid token for this attempt.
    public bool HasAccess(HttpRequest request, TestAttempt attempt)
    {
        var credentials = ReadCookie(request, attempt.AttemptPublicId);

        return credentials != null &&
               HashMatches(credentials.AccessToken, attempt.AccessTokenHash);
    }

    public bool ResumeCodeMatches(TestAttempt attempt, string? enteredCode)
    {
        var normalized = NormalizeResumeCode(enteredCode);

        return normalized.Length == ResumeCodeLength &&
               HashMatches(normalized, attempt.ResumeCodeHash);
    }

    private static string CookieName(Guid attemptPublicId) =>
        CookiePrefix + attemptPublicId.ToString("N");
}
