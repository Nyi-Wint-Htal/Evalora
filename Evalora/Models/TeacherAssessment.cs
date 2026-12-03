namespace Evalora.Models;

public class TeacherAssessment
{
    public int Id { get; set; }

    public int TestId { get; set; }

    public string TeacherId { get; set; } = string.Empty;

    public Guid PublicId { get; set; } = Guid.NewGuid();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // When false, the student link stops accepting new or resumed
    // attempts. Completed results remain available to the teacher.
    public bool IsOpen { get; set; } = true;

    public Test Test { get; set; } = null!;

    public ApplicationUser Teacher { get; set; } = null!;

    public ICollection<TestAttempt> TestAttempts { get; set; }
        = new List<TestAttempt>();
}