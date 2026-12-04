using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services.Accounts;

/// <summary>
/// Server-side record of each signed-in browser. The session id travels in
/// the authentication cookie as the "ev_sid" claim and is checked on every
/// request, so revoking a session signs that browser out immediately.
/// </summary>
public class SessionService
{
    public const string ClaimType = "ev_sid";
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(5);

    private readonly EvaloraDbContext _db;
    private readonly TimeProvider _time;

    public SessionService(EvaloraDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    public static Guid? GetSessionId(ClaimsPrincipal? principal) =>
        Guid.TryParse(principal?.FindFirstValue(ClaimType), out var id) ? id : null;

    public async Task<Guid> CreateAsync(string userId, HttpContext http, bool persistent)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var userAgent = http.Request.Headers.UserAgent.ToString();
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CreatedAt = now,
            LastSeenAt = now,
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = userAgent.Length > 300 ? userAgent[..300] : userAgent,
            IsPersistent = persistent
        };
        _db.UserSessions.Add(session);
        await _db.SaveChangesAsync();
        return session.Id;
    }

    /// <summary>True if the session exists, belongs to the user and is not revoked. Updates LastSeenAt occasionally.</summary>
    public async Task<bool> IsActiveAsync(Guid sessionId, string userId)
    {
        var session = await _db.UserSessions.AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null)
            .Select(s => new { s.LastSeenAt })
            .FirstOrDefaultAsync();
        if (session is null)
        {
            return false;
        }

        var now = _time.GetUtcNow().UtcDateTime;
        if (now - session.LastSeenAt > TouchInterval)
        {
            await _db.UserSessions.Where(s => s.Id == sessionId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSeenAt, now));
        }
        return true;
    }

    public Task<List<UserSession>> ListActiveAsync(string userId) =>
        _db.UserSessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync();

    public Task<int> RevokeAsync(string userId, Guid sessionId, string reason)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return _db.UserSessions
            .Where(s => s.UserId == userId && s.Id == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.RevokedAt, now)
                .SetProperty(s => s.RevokedReason, reason));
    }

    /// <summary>Revokes every active session of the user except <paramref name="keep"/>.</summary>
    public Task<int> RevokeAllAsync(string userId, string reason, Guid? keep = null)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return _db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && (keep == null || s.Id != keep))
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.RevokedAt, now)
                .SetProperty(s => s.RevokedReason, reason));
    }

    /// <summary>A short, honest label from the User-Agent ("Chrome on Windows"). Not a device fingerprint.</summary>
    public static string Describe(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Unknown browser";
        }

        var ua = userAgent;
        var browser =
            ua.Contains("Edg/") ? "Edge" :
            ua.Contains("OPR/") ? "Opera" :
            ua.Contains("SamsungBrowser") ? "Samsung Internet" :
            ua.Contains("Firefox/") ? "Firefox" :
            ua.Contains("Chrome/") || ua.Contains("CriOS") ? "Chrome" :
            ua.Contains("Safari/") ? "Safari" : "Unknown browser";
        var os =
            ua.Contains("iPhone") ? "iPhone" :
            ua.Contains("iPad") ? "iPad" :
            ua.Contains("Android") ? "Android" :
            ua.Contains("Windows") ? "Windows" :
            ua.Contains("Mac OS X") || ua.Contains("Macintosh") ? "macOS" :
            ua.Contains("CrOS") ? "ChromeOS" :
            ua.Contains("Linux") ? "Linux" : null;
        return os is null ? browser : $"{browser} on {os}";
    }

    /// <summary>Shows only the network part of an address, e.g. "203.0.113.x".</summary>
    public static string MaskIp(string? ip)
    {
        if (string.IsNullOrEmpty(ip)) return "Unknown";
        if (ip.StartsWith("::ffff:")) ip = ip[7..];
        var dot = ip.LastIndexOf('.');
        if (dot > 0 && !ip.Contains(':')) return ip[..dot] + ".x";
        var parts = ip.Split(':');
        return parts.Length > 2 ? string.Join(':', parts.Take(3)) + ":…" : ip;
    }
}
