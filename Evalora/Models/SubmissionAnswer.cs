namespace Evalora.Models;

public class SubmissionAnswer
{
    public int Id { get; set; }

    public int TestAttemptId { get; set; }

    public int AttemptQuestionId { get; set; }

    public string? AnswerDataJson { get; set; }

    public decimal AwardedMarks { get; set; }

    public bool IsCorrect { get; set; }

    public TestAttempt TestAttempt { get; set; } = null!;

    public AttemptQuestion AttemptQuestion { get; set; } = null!;
}