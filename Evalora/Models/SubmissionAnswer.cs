namespace Evalora.Models;

public class SubmissionAnswer
{
    public int Id { get; set; }

    public int TestAttemptId { get; set; }

    public int AttemptQuestionId { get; set; }

    public string? AnswerDataJson { get; set; }

    // Effective result: the manual override when there is one, otherwise
    // the automatic grade. Scores, counts and averages read these.
    public decimal AwardedMarks { get; set; }

    public bool IsCorrect { get; set; }

    // Automatic grade recorded at submission. Never changed by a manual
    // override, so the original result can always be seen and restored.
    public bool AutoIsCorrect { get; set; }

    public decimal AutoAwardedMarks { get; set; }

    // Manual override by a reviewer. Both values are set together or both
    // are null (database check constraint).
    public bool? ManualIsCorrect { get; set; }

    public decimal? ManualAwardedMarks { get; set; }

    public DateTime? ManuallyGradedAt { get; set; }

    public string? ManuallyGradedById { get; set; }

    public ApplicationUser? ManuallyGradedBy { get; set; }

    public bool HasManualOverride => ManualIsCorrect.HasValue && ManualAwardedMarks.HasValue;

    /// <summary>Records the automatic grade and makes it the effective result (clears any override).</summary>
    public void SetAutomaticGrade(bool isCorrect, decimal awardedMarks)
    {
        AutoIsCorrect = isCorrect;
        AutoAwardedMarks = awardedMarks;
        ClearManualGrade();
    }

    /// <summary>Applies a manual override. The automatic grade is kept.</summary>
    public void SetManualGrade(bool isCorrect, decimal awardedMarks, string reviewerId, DateTime at)
    {
        ManualIsCorrect = isCorrect;
        ManualAwardedMarks = awardedMarks;
        ManuallyGradedById = reviewerId;
        ManuallyGradedAt = at;
        IsCorrect = isCorrect;
        AwardedMarks = awardedMarks;
    }

    /// <summary>Removes the override; the automatic grade becomes the effective result again.</summary>
    public void ClearManualGrade()
    {
        ManualIsCorrect = null;
        ManualAwardedMarks = null;
        ManuallyGradedById = null;
        ManuallyGradedAt = null;
        IsCorrect = AutoIsCorrect;
        AwardedMarks = AutoAwardedMarks;
    }

    public TestAttempt TestAttempt { get; set; } = null!;

    public AttemptQuestion AttemptQuestion { get; set; } = null!;
}
