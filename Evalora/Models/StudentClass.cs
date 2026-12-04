namespace Evalora.Models;

/// <summary>
/// A group of students taught by one teacher (for example "Level 2 – Room B").
/// Students enter the class code when they start an assessment; their
/// attempt is then permanently linked to the class by id, so renaming the
/// class, regenerating its code or deactivating it never changes past
/// submissions.
/// </summary>
public class StudentClass
{
    public int Id { get; set; }

    /// <summary>Owning teacher. Only this teacher's assessment links accept the code.</summary>
    public string TeacherId { get; set; } = string.Empty;
    public ApplicationUser? Teacher { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Optional. When set, the code works only for assessments at this level.</summary>
    public int? LevelId { get; set; }
    public Level? Level { get; set; }

    /// <summary>Current code: 8 characters from an unambiguous alphabet, stored without the dash. Unique.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>When false, the code is refused for new attempts.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }
    public DateTime CodeChangedAt { get; set; }

    public ICollection<TestAttempt> Attempts { get; set; } = new List<TestAttempt>();

    /// <summary>Weekly lessons of this class in the teaching timetable (used for attendance).</summary>
    public ICollection<Teaching.TeachingSchedule> Schedules { get; set; } = new List<Teaching.TeachingSchedule>();
}
