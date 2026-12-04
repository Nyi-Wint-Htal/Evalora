using System.Globalization;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Mvc;

namespace Evalora.Areas.Admin.Pages.Teaching;

public class ReportsModel : TeachingPageModel
{
    private readonly AttendanceReportService _reports;

    public ReportsModel(ClassSessionService sessions, AttendanceReportService reports, SchoolClock clock) : base(sessions, clock) =>
        _reports = reports;

    public bool Monthly { get; private set; }
    public DateOnly Date { get; private set; }
    public DateOnly Month { get; private set; }
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    public string? TeacherId { get; private set; }
    public AttendanceReportService.PeriodReport Report { get; private set; } = null!;
    public DateOnly Today { get; private set; }

    public string PeriodLabel => Monthly ? Month.ToString("MMMM yyyy") : Date.ToString("dddd d MMMM yyyy");
    public string MonthIso => Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private async Task ResolveAsync(string? view, string? date, string? month, string? teacher)
    {
        Today = Clock.Today;
        Monthly = view != "daily";
        Date = ParseDate(date) ?? Today;
        Month = DateOnly.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m)
            ? m : new DateOnly(Today.Year, Today.Month, 1);
        (From, To) = Monthly ? (Month, Month.AddMonths(1).AddDays(-1)) : (Date, Date);
        await LoadTeachersAsync();
        // Former (deactivated) teachers can still be reported on.
        var all = await Sessions.TeachersAsync(includeInactive: true);
        TeacherId = teacher != null && all.Any(t => t.Id == teacher) ? teacher : null;
        if (TeacherId != null && Teachers.All(t => t.Id != TeacherId)) Teachers.Add(all.First(t => t.Id == TeacherId));
    }

    public async Task OnGetAsync(string? view, string? date, string? month, string? teacher)
    {
        await ResolveAsync(view, date, month, teacher);
        Report = await _reports.PeriodAsync(From, To, TeacherId);
    }

    /// <summary>CSV download. kind=summary (per teacher) or classes (one row per class).</summary>
    public async Task<IActionResult> OnGetExportAsync(string? view, string? date, string? month, string? teacher, string? kind)
    {
        await ResolveAsync(view, date, month, teacher);
        var period = Monthly ? MonthIso : Iso(Date);
        var scope = TeacherId is null ? "all-teachers" : Slug(Teachers.First(t => t.Id == TeacherId).UserName ?? "teacher");
        var rows = new List<IEnumerable<object?>>();

        if (kind == "classes")
        {
            var names = (await Sessions.TeachersAsync(includeInactive: true)).ToDictionary(t => t.Id, t => t.FullName);
            rows.Add(new object?[] { "Date", "Day", "Start", "End", "Teacher", "Class", "Type", "Status", "Counted in totals", "Note", "Moved from", "Moved to" });
            foreach (var s in await _reports.ClassesAsync(From, To, TeacherId))
            {
                rows.Add(new object?[]
                {
                    Iso(s.Date), s.Date.DayOfWeek.ToString(), Hm(s.StartTime), Hm(s.EndTime),
                    names.GetValueOrDefault(s.TeacherId) ?? "Former teacher", s.Label, OriginLabel(s.Origin), StatusLabel(s.Status),
                    s.Status == ClassStatus.Rescheduled ? "No (replacement counted)" : "Yes", s.StatusNote,
                    s.RescheduledFrom is { } f ? $"{Iso(f.Date)} {Hm(f.StartTime)}" : null,
                    s.RescheduledTo is { } t ? $"{Iso(t.Date)} {Hm(t.StartTime)}" : null
                });
            }
            return File(AttendanceReportService.ToCsv(rows), "text/csv; charset=utf-8", $"evalora-classes-{period}-{scope}.csv");
        }

        var report = await _reports.PeriodAsync(From, To, TeacherId);
        rows.Add(new object?[] { "Attendance report", PeriodLabel, $"School time zone: {Clock.Zone.Id}" });
        rows.Add(Array.Empty<object?>());
        rows.Add(AttendanceReportService.SummaryHeader());
        foreach (var r in report.Rows) rows.Add(AttendanceReportService.SummaryRow(r.Name, r.Username, r.Totals));
        if (TeacherId is null) rows.Add(AttendanceReportService.SummaryRow("All teachers", null, report.Totals));
        rows.Add(Array.Empty<object?>());
        rows.Add(new object?[] { "How it's calculated", AttendanceReportService.Formulas });
        return File(AttendanceReportService.ToCsv(rows), "text/csv; charset=utf-8", $"evalora-attendance-{period}-{scope}.csv");
    }

    private static string Slug(string value) =>
        new string(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-').ToArray());
}
