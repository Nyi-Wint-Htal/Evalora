namespace Evalora.Models;

/// <summary>
/// One signed-in browser. The id is stored in the authentication cookie
/// (claim "ev_sid"); every request checks that the session still exists and
/// has not been revoked, so "sign out other sessions" takes effect at once.
/// </summary>
public class UserSession
{
    public Guid Id { get; set; }

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }

    /// <summary>Client address as reported by the proxy (shown masked).</summary>
    public string? IpAddress { get; set; }

    /// <summary>Raw User-Agent, truncated.</summary>
    public string? UserAgent { get; set; }

    public bool IsPersistent { get; set; }

    public DateTime? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }
}
