namespace Evalora.Models.Teaching;

public enum ClassOrigin
{
    /// <summary>Generated from a recurring weekly schedule.</summary>
    Recurring = 0,
    /// <summary>An additional one-time class.</summary>
    OneOff = 1,
    /// <summary>The new occurrence of a rescheduled class.</summary>
    Replacement = 2
}

public enum ClassStatus
{
    Pending = 0,
    Conducted = 1,
    TeacherAbsent = 2,
    TeacherCancelled = 3,
    SchoolCancelled = 4,
    /// <summary>Moved to another date; the replacement occurrence carries the obligation.</summary>
    Rescheduled = 5
}

/// <summary>
/// One scheduled class on one date (school-local time) and its outcome.
/// Daily and monthly figures are always calculated from these rows.
/// </summary>
public class ClassSession
{
    public int Id { get; set; }

    public string TeacherId { get; set; } = string.Empty;
    public ApplicationUser? Teacher { get; set; }

    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    public string? Label { get; set; }
    public string? Notes { get; set; }

    public ClassOrigin Origin { get; set; }

    /// <summary>The weekly schedule this occurrence came from (recurring only).</summary>
    public int? ScheduleId { get; set; }
    public TeachingSchedule? Schedule { get; set; }

    /// <summary>For a replacement: the original occurrence that was rescheduled.</summary>
    public int? RescheduledFromId { get; set; }
    public ClassSession? RescheduledFrom { get; set; }
    public ClassSession? RescheduledTo { get; set; }

    public ClassStatus Status { get; set; } = ClassStatus.Pending;
    public string? StatusNote { get; set; }
    public DateTime? StatusChangedAt { get; set; }
    public string? StatusChangedById { get; set; }

    /// <summary>Set when a school closure cancelled this class automatically.</summary>
    public int? ClosureId { get; set; }
    public SchoolClosure? Closure { get; set; }

    public DateTime CreatedAt { get; set; }
    public string? CreatedById { get; set; }

    /// <summary>PostgreSQL xmin, for optimistic concurrency.</summary>
    public uint Version { get; set; }

    public List<AttendanceAudit> AuditEntries { get; set; } = new();
}
