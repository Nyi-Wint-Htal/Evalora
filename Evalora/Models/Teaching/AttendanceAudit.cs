namespace Evalora.Models.Teaching;

/// <summary>Append-only history of every change to a class outcome.</summary>
public class AttendanceAudit
{
    public long Id { get; set; }

    public int ClassSessionId { get; set; }
    public ClassSession? ClassSession { get; set; }

    public ClassStatus FromStatus { get; set; }
    public ClassStatus ToStatus { get; set; }

    public string ChangedById { get; set; } = string.Empty;
    public ApplicationUser? ChangedBy { get; set; }

    public DateTime ChangedAt { get; set; }

    public string? Note { get; set; }
}
