namespace Evalora.Models;

public class TestAttempt
{
    public int Id { get; set; }

    public int TestId { get; set; }

    public int TestVersionId { get; set; }

    // Non-guessable identifier used in student-facing URLs.
    // The integer Id stays internal (teacher/admin pages only).
    public Guid AttemptPublicId { get; set; } = Guid.NewGuid();

    // SHA-256 (hex) of the secret held in the student's browser cookie.
    // Only the browser that started or resumed the attempt can use it.
    public string AccessTokenHash { get; set; } = string.Empty;

    // SHA-256 (hex) of the resume code shown to the student. Used to
    // resume on another device; the plain code is never stored.
    public string ResumeCodeHash { get; set; } = string.Empty;

    // Failed resume-code entries; resuming is blocked at the limit
    // until a teacher issues a new code.
    public int FailedResumeAttempts { get; set; }

    // Student information
    public string StudentName { get; set; } = string.Empty;

    public string StudentEmail { get; set; } = string.Empty;

    public string NormalizedEmail { get; set; } = string.Empty;

    // Attempt lifecycle
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    // Fixed server-side deadline captured when this attempt begins.
    public DateTime? DeadlineAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    // Updated on every autosave so concurrent writers touch this row
    // and are detected by the optimistic concurrency token.
    public DateTime? LastSavedAt { get; set; }

    // PostgreSQL xmin system column, mapped as a concurrency token.
    public uint RowVersion { get; set; }

    public bool IsCompleted { get; set; }

    // Submission/result information
    public DateTime? SubmittedAt { get; set; }

    public decimal? Score { get; set; }

    public decimal? MaxScore { get; set; }

    // Retired: score-sharing consent is no longer asked. Kept so past
    // attempts keep their recorded answer; new attempts leave it false.
    public bool ScoreSharingConsent { get; set; }

    public DateTime? ConsentUpdatedAt { get; set; }

    // Relationships
    public Test Test { get; set; } = null!;

    public TestVersion TestVersion { get; set; } = null!;

    public ICollection<AttemptQuestion> Questions { get; set; }
        = new List<AttemptQuestion>();

    public ICollection<SubmissionAnswer> Answers { get; set; }
        = new List<SubmissionAnswer>();
    
    // Class the student entered a code for when starting. Set once on the
    // server from the validated code; null for attempts made before class
    // codes existed (shown as "Unassigned").
    public int? StudentClassId { get; set; }

    public StudentClass? StudentClass { get; set; }

    public int? TeacherAssessmentId { get; set; }

    public TeacherAssessment? TeacherAssessment { get; set; }
}