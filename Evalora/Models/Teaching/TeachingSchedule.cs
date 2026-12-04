namespace Evalora.Models.Teaching;

/// <summary>
/// A recurring weekly class for one teacher, in school-local time. Editing a
/// schedule from a given date closes this row (EffectiveTo) and creates a new
/// one (ReplacesScheduleId), so class occurrences already generated, and their
/// attendance, keep the schedule they came from.
/// </summary>
public class TeachingSchedule
{
    public int Id { get; set; }

    public string TeacherId { get; set; } = string.Empty;
    public ApplicationUser? Teacher { get; set; }

    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    public string? Label { get; set; }
    public string? Notes { get; set; }

    /// <summary>The teacher's class (with a class code) these lessons are for, if any.</summary>
    public int? StudentClassId { get; set; }
    public StudentClass? StudentClass { get; set; }

    public DateOnly EffectiveFrom { get; set; }
    /// <summary>Last date the schedule applies (inclusive). Null means open-ended.</summary>
    public DateOnly? EffectiveTo { get; set; }

    /// <summary>The earlier version this row replaced when the schedule was edited.</summary>
    public int? ReplacesScheduleId { get; set; }
    public TeachingSchedule? ReplacesSchedule { get; set; }

    public DateTime CreatedAt { get; set; }
    public string CreatedById { get; set; } = string.Empty;
    public DateTime? EndedAt { get; set; }

    public bool AppliesOn(DateOnly date) =>
        date.DayOfWeek == DayOfWeek && date >= EffectiveFrom && (EffectiveTo is null || date <= EffectiveTo);
}
