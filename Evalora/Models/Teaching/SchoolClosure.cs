namespace Evalora.Models.Teaching;

/// <summary>A holiday or closure day. Classes on this date are recorded as school cancellations.</summary>
public class SchoolClosure
{
    public int Id { get; set; }

    public DateOnly Date { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
    public string CreatedById { get; set; } = string.Empty;
}
