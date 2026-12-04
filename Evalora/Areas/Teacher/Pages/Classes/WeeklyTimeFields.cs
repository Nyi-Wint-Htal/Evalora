namespace Evalora.Areas.Teacher.Pages.Classes;

/// <summary>Model of the _WeeklyTimeFields partial (day, start, end, first lesson date).</summary>
public sealed record WeeklyTimeFields(string IdPrefix, string MinDate, DayOfWeek? Day, TimeOnly? Start, TimeOnly? End, DateOnly? From, bool Invalid);
