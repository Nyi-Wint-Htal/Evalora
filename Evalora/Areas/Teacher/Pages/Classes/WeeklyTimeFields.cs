namespace Evalora.Areas.Teacher.Pages.Classes;

/// <summary>Model of the _WeeklyTimeFields partial (days, start, end, first lesson date).</summary>
public sealed record WeeklyTimeFields(string IdPrefix, string MinDate, string DefaultDate, IReadOnlyCollection<DayOfWeek> Days, TimeOnly? Start, TimeOnly? End, DateOnly? From, bool Invalid);
