namespace Evalora.Models;

public class QuestionAcceptedAnswer
{
    public int Id { get; set; }

    public int QuestionId { get; set; }

    public string AnswerText { get; set; } = string.Empty;

    public Question Question { get; set; } = null!;
}