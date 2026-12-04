namespace Evalora.Models;

/// <summary>Append-only log of administrative actions (visible to the Super Admin).</summary>
public class AdminActivity
{
    public long Id { get; set; }

    public string ActorId { get; set; } = string.Empty;
    public ApplicationUser? Actor { get; set; }

    /// <summary>Short machine-readable action, such as "admin.invited".</summary>
    public string Action { get; set; } = string.Empty;

    public string? TargetType { get; set; }
    public string? TargetId { get; set; }

    /// <summary>Human-readable summary. Never contains passwords or tokens.</summary>
    public string Summary { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
}
