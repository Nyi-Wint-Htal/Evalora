namespace Evalora.Models;

public class Question
{
    public int Id { get; set; }

    public string Text { get; set; } = string.Empty;

    public string QuestionType { get; set; } = string.Empty;

    public string? ConfigurationJson { get; set; }

    public int SubjectId { get; set; }

    public int LevelId { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The shared reading passage this question belongs to, if any.</summary>
    public int? PassageId { get; set; }

    /// <summary>Position of the question within its passage (1, 2, …).</summary>
    public int PassageOrder { get; set; }

    public Passage? Passage { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Subject Subject { get; set; } = null!;

    public Level Level { get; set; } = null!;

    public ICollection<QuestionOption> Options { get; set; } =
        new List<QuestionOption>();

    public ICollection<QuestionAcceptedAnswer> AcceptedAnswers { get; set; } =
        new List<QuestionAcceptedAnswer>();

    public ICollection<TestQuestion> TestQuestions { get; set; } =
        new List<TestQuestion>();
}