namespace Evalora.Models;

public class Test
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int SubjectId { get; set; }

    public int LevelId { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;

    public Guid PublicId { get; set; } = Guid.NewGuid();

    public bool IsPublished { get; set; }

    /// <summary>Hidden from the assessment list and from teachers; results are kept. Never published while archived.</summary>
    public bool IsArchived { get; set; }

    public DateTime? ArchivedAt { get; set; }

    // Null means the assessment has no time limit.
    public int? TimeLimitMinutes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Subject Subject { get; set; } = null!;

    public Level Level { get; set; } = null!;

    public ApplicationUser CreatedByUser { get; set; } = null!;

    public ICollection<TestQuestion> TestQuestions { get; set; } =
        new List<TestQuestion>();

    public ICollection<TestVersion> Versions { get; set; } =
        new List<TestVersion>();

    public ICollection<TestAttempt> TestAttempts { get; set; }
        = new List<TestAttempt>();
    
    public ICollection<TeacherAssessment> TeacherAssessments { get; set; }
        = new List<TeacherAssessment>();
}