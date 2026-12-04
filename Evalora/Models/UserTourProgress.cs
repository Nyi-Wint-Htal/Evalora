namespace Evalora.Models;

/// <summary>
/// How a staff member left one onboarding tour (per tour key and version).
/// One row per (user, tour, version): replaying a tour updates the row.
/// </summary>
public class UserTourProgress
{
    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }

    /// <summary>Tour identifier, e.g. "teacher", "admin", "superadmin".</summary>
    public string TourKey { get; set; } = string.Empty;

    /// <summary>Content version of the tour; a new version is offered again.</summary>
    public int Version { get; set; }

    /// <summary>"Completed" or "Skipped". Completed is never downgraded.</summary>
    public string Outcome { get; set; } = TourOutcomes.Completed;

    /// <summary>When the tour was first finished, if ever.</summary>
    public DateTime? CompletedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>How many times it was finished (first run and replays).</summary>
    public int TimesCompleted { get; set; }
}

public static class TourOutcomes
{
    public const string Completed = "Completed";
    public const string Skipped = "Skipped";
}
