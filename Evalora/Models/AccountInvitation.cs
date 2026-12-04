namespace Evalora.Models;

public enum InvitationKind
{
    /// <summary>Invite someone to create an Admin account.</summary>
    Invite = 0,
    /// <summary>Activate an Admin account created by the Super Admin (set a password).</summary>
    Activation = 1
}

/// <summary>
/// Single-use, expiring link for administrator invitations and activations.
/// Only a SHA-256 hash of the token is stored; the token itself is shown or
/// emailed once and never logged.
/// </summary>
public class AccountInvitation
{
    public int Id { get; set; }

    public InvitationKind Kind { get; set; }

    public string Role { get; set; } = Roles.Admin;

    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;

    public string? FullName { get; set; }

    /// <summary>For activations: the pre-created account.</summary>
    public string? UserId { get; set; }
    public ApplicationUser? User { get; set; }

    public string TokenHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    public string CreatedById { get; set; } = string.Empty;
    public ApplicationUser? CreatedBy { get; set; }

    /// <summary>True when the link was sent by email (accepting it proves the address).</summary>
    public bool DeliveredByEmail { get; set; }

    public bool IsPending(DateTime now) => AcceptedAt is null && RevokedAt is null && ExpiresAt > now;
}
