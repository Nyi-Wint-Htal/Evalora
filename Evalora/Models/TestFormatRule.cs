namespace Evalora.Models;

public class TestFormatRule
{
    public int Id { get; set; }

    public int TestId { get; set; }

    public int TestVersionId { get; set; }

    public string QuestionType { get; set; } = string.Empty;

    public int QuestionCount { get; set; }

    public decimal MarksPerQuestion { get; set; } = 1.0m;

    public TestVersion TestVersion { get; set; } = null!;
}
