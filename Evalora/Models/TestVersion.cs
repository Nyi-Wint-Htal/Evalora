namespace Evalora.Models;

public class TestVersion
{
    public int Id { get; set; }

    public int TestId { get; set; }
    
    public int VersionNumber { get; set; }
    
    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTime PublishedAt { get; set; } = DateTime.UtcNow;

    public Test Test { get; set; } = null!;

    public ICollection<TestVersionQuestion> Questions { get; set; } =
        new List<TestVersionQuestion>();

    public ICollection<TestAttempt> TestAttempts { get; set; }
        = new List<TestAttempt>();
    
    public ICollection<TestFormatRule> FormatRules { get; set; } =
        new List<TestFormatRule>();
}