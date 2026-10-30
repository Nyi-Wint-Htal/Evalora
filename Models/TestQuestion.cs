namespace Evalora.Models;

public class TestQuestion
{
    public int Id { get; set; }

    public int TestId { get; set; }

    public int QuestionId { get; set; }

    public int SortOrder { get; set; }

    public decimal Marks { get; set; } = 1.0m;

    public Test Test { get; set; } = null!;

    public Question Question { get; set; } = null!;
}