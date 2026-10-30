namespace Evalora.Models;

public class TestAttempt
{
    public int Id { get; set; }

    public int TestId { get; set; }

    public int TestVersionId { get; set; }

    // Student information
    public string StudentName { get; set; } = string.Empty;

    public string StudentEmail { get; set; } = string.Empty;

    public string NormalizedEmail { get; set; } = string.Empty;

    // Attempt lifecycle
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public DateTime? CompletedAt { get; set; }

    public bool IsCompleted { get; set; }

    // Submission/result information
    public DateTime? SubmittedAt { get; set; }

    public decimal? Score { get; set; }

    public decimal? MaxScore { get; set; }

    // Score-sharing consent
    public bool ScoreSharingConsent { get; set; }

    public DateTime? ConsentUpdatedAt { get; set; }

    // Relationships
    public Test Test { get; set; } = null!;

    public TestVersion TestVersion { get; set; } = null!;

    public ICollection<AttemptQuestion> Questions { get; set; }
        = new List<AttemptQuestion>();

    public ICollection<SubmissionAnswer> Answers { get; set; }
        = new List<SubmissionAnswer>();
    
    public int? TeacherAssessmentId { get; set; }

    public TeacherAssessment? TeacherAssessment { get; set; }
}