using Evalora.Data;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Teaching;

public class AttendanceModel : TeachingPageModel
{
    private readonly EvaloraDbContext _db;
    private readonly AttendanceReportService _reports;

    public AttendanceModel(EvaloraDbContext db, ClassSessionService sessions, AttendanceReportService reports, SchoolClock clock)
        : base(sessions, clock)
    {
        _db = db;
        _reports = reports;
    }

    public record AuditRow(DateTime At, string Who, ClassStatus From, ClassStatus To, string? Note);

    public DateOnly Date { get; private set; }
    public DateOnly Today { get; private set; }
    public string? TeacherId { get; private set; }
    public AttendanceReportService.DailyOverview Overview { get; private set; } = null!;
    public Dictionary<int, List<AuditRow>> History { get; private set; } = new();
    public Dictionary<string, string> Names { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(string? date, string? teacher)
    {
        Today = Clock.Today;
        Date = ParseDate(date) ?? Today;
        var horizon = Today.AddDays(ClassSessionService.HorizonDays);
        if (Date > horizon)
        {
            TempData["ErrorMessage"] = $"Classes are planned up to {ClassSessionService.HorizonDays} days ahead.";
            return RedirectToPage(new { date = Iso(horizon), teacher });
        }
        await LoadTeachersAsync();
        TeacherId = ValidTeacher(teacher);
        Overview = await _reports.DailyAsync(Date, TeacherId);

        var ids = Overview.Teachers.SelectMany(t => t.Sessions).Select(s => s.Id).ToList();
        History = (await _db.AttendanceAudits.AsNoTracking()
                .Where(a => ids.Contains(a.ClassSessionId))
                .OrderByDescending(a => a.ChangedAt).ThenByDescending(a => a.Id)
                .Select(a => new { a.ClassSessionId, Row = new AuditRow(a.ChangedAt, a.ChangedBy!.FullName, a.FromStatus, a.ToStatus, a.Note) })
                .ToListAsync())
            .GroupBy(x => x.ClassSessionId).ToDictionary(g => g.Key, g => g.Select(x => x.Row).ToList());
        var changers = Overview.Teachers.SelectMany(t => t.Sessions).Select(s => s.StatusChangedById).OfType<string>().Distinct().ToList();
        Names = await _db.Users.AsNoTracking().Where(u => changers.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return Page();
    }

    private IActionResult BackTo(string? date, string? teacher, int? id) =>
        RedirectToPage("/Teaching/Attendance", null, new { date, teacher }, id is int i ? $"class-{i}" : null);

    public async Task<IActionResult> OnPostStatusAsync(int id, ClassStatus status, string? note, uint? version, string? date, string? teacher)
    {
        var result = await Sessions.SetStatusAsync(id, status, note, version, ActorId);
        Flash(result, status == ClassStatus.Pending ? "Outcome cleared. The class is pending again." : $"Marked {StatusLabel(status).ToLowerInvariant()}.");
        return BackTo(date, teacher, id);
    }

    public async Task<IActionResult> OnPostRescheduleAsync(int id, DateOnly? newDate, TimeOnly? start, TimeOnly? end, string? note, string? date, string? teacher)
    {
        if (newDate is null || start is null || end is null)
        {
            TempData["ErrorMessage"] = "Choose the new date, start time and end time.";
            return BackTo(date, teacher, id);
        }
        var result = await Sessions.RescheduleAsync(id, newDate.Value, start.Value, end.Value, note, ActorId);
        Flash(result, $"Class moved to {newDate.Value:dddd d MMMM}, {Range(start.Value, end.Value)}. The original is kept as \"Rescheduled\".");
        return BackTo(date, teacher, id);
    }

    public async Task<IActionResult> OnPostUndoAsync(int id, string? date, string? teacher)
    {
        var result = await Sessions.UndoRescheduleAsync(id, ActorId);
        Flash(result, "Reschedule undone. The class is back on its original date and pending.");
        return BackTo(date, teacher, id);
    }
}
