namespace Evalora.Models;

public class AttemptQuestion
{
    public int Id { get; set; }

    public int TestAttemptId { get; set; }

    public int? SourceQuestionId { get; set; }

    public string QuestionText { get; set; } = string.Empty;

    public string QuestionType { get; set; } = string.Empty;

    public string? QuestionDataJson { get; set; }

    public string? AnswerKeyJson { get; set; }

    public int SortOrder { get; set; }

    public decimal Marks { get; set; } = 1.0m;

    public TestAttempt TestAttempt { get; set; } = null!;

    public ICollection<SubmissionAnswer> SubmissionAnswers { get; set; }
        = new List<SubmissionAnswer>();
}