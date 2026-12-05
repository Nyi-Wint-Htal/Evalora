namespace Evalora.Models;

/// <summary>
/// A reading passage shared by a group of questions. Students see it once,
/// above all of its questions, in the order set by <see cref="Question.PassageOrder"/>.
/// </summary>
public class Passage
{
    public int Id { get; set; }

    /// <summary>Optional heading shown at the top of the passage.</summary>
    public string? Title { get; set; }

    public string Text { get; set; } = string.Empty;

    public int SubjectId { get; set; }

    public int LevelId { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Subject Subject { get; set; } = null!;

    public Level Level { get; set; } = null!;

    public ICollection<Question> Questions { get; set; } = new List<Question>();
}
