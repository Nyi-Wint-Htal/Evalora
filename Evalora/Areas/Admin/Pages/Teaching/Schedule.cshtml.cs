using Evalora.Data;
using Evalora.Models.Teaching;
using Evalora.Services.Accounts;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Teaching;

public class ScheduleModel : TeachingPageModel
{
    private readonly EvaloraDbContext _db;
    private readonly ActivityLog _log;

    public ScheduleModel(EvaloraDbContext db, ClassSessionService sessions, SchoolClock clock, ActivityLog log) : base(sessions, clock)
    {
        _db = db;
        _log = log;
    }

    /// <summary>A weekly class row. Lessons and Recorded count every version of it, for the delete confirmation.</summary>
    public record WeeklyRow(TeachingSchedule Schedule, string TeacherName, bool Upcoming, int Lessons = 0, int Recorded = 0, bool Latest = true)
    {
        public string DeleteMessage => Lessons == 0
            ? "This weekly class, including any earlier or upcoming versions of it, is removed from the timetable. It has no classes yet."
            : $"This permanently removes the weekly class (every version of it), all {Lessons} of its class{(Lessons == 1 ? "" : "es")}" +
              (Recorded > 0 ? $", including {Recorded} with recorded attendance," : "") +
              " and their history from attendance and reports. To stop it but keep its attendance, deactivate it instead.";
    }
    public record ClassRow(ClassSession Session, string TeacherName);
    public record ClosureRow(SchoolClosure Closure, int Cancelled);

    public string? TeacherId { get; private set; }
    public bool ShowPast { get; private set; }
    public DateOnly Today { get; private set; }
    public List<WeeklyRow> Weekly { get; private set; } = new();
    public List<WeeklyRow> Past { get; private set; } = new();
    public List<ClassRow> OneOffs { get; private set; } = new();
    public List<ClosureRow> Closures { get; private set; } = new();

    [BindProperty] public DateOnly? ClosureDate { get; set; }
    [BindProperty] public string? ClosureName { get; set; }

    public const int UpcomingDays = 60;

    public async Task OnGetAsync(string? teacher, bool past = false)
    {
        await LoadTeachersAsync();
        TeacherId = ValidTeacher(teacher);
        ShowPast = past;
        Today = Clock.Today;

        var names = (await Sessions.TeachersAsync(includeInactive: true)).ToDictionary(t => t.Id, t => t.FullName);
        string Name(string id) => names.GetValueOrDefault(id) ?? "Former teacher";

        var schedules = await _db.TeachingSchedules.AsNoTracking()
            .Where(s => TeacherId == null || s.TeacherId == TeacherId)
            .ToListAsync();

        // Count classes per version chain (a weekly class and the versions it replaced).
        var byId = schedules.ToDictionary(s => s.Id);
        var replaced = schedules.Where(s => s.ReplacesScheduleId != null).Select(s => s.ReplacesScheduleId!.Value).ToHashSet();
        int Root(TeachingSchedule s)
        {
            while (s.ReplacesScheduleId is int prev && byId.TryGetValue(prev, out var p)) s = p;
            return s.Id;
        }
        var ids = schedules.Select(s => s.Id).ToList();
        var counts = (await _db.ClassSessions.AsNoTracking()
                .Where(c => c.ScheduleId != null && ids.Contains(c.ScheduleId.Value))
                .GroupBy(c => c.ScheduleId!.Value)
                .Select(g => new { Id = g.Key, Lessons = g.Count(), Recorded = g.Count(c => c.Status != ClassStatus.Pending) })
                .ToListAsync())
            // Replacement classes a lesson was moved to are deleted with it too.
            .Concat(await _db.ClassSessions.AsNoTracking()
                .Where(c => c.RescheduledFrom != null && c.RescheduledFrom.ScheduleId != null && ids.Contains(c.RescheduledFrom.ScheduleId.Value))
                .GroupBy(c => c.RescheduledFrom!.ScheduleId!.Value)
                .Select(g => new { Id = g.Key, Lessons = g.Count(), Recorded = g.Count(c => c.Status != ClassStatus.Pending) })
                .ToListAsync())
            .GroupBy(c => Root(byId[c.Id]))
            .ToDictionary(g => g.Key, g => (Lessons: g.Sum(c => c.Lessons), Recorded: g.Sum(c => c.Recorded)));
        WeeklyRow Row(TeachingSchedule s, bool upcoming)
        {
            var (lessons, recorded) = counts.GetValueOrDefault(Root(s));
            return new WeeklyRow(s, Name(s.TeacherId), upcoming, lessons, recorded, !replaced.Contains(s.Id));
        }

        Weekly = schedules.Where(s => s.EffectiveTo == null || s.EffectiveTo >= Today)
            .Select(s => Row(s, s.EffectiveFrom > Today))
            .OrderBy(r => Array.IndexOf(Week, r.Schedule.DayOfWeek)).ThenBy(r => r.Schedule.StartTime).ThenBy(r => r.TeacherName)
            .ToList();
        Past = schedules.Where(s => s.EffectiveTo != null && s.EffectiveTo < Today)
            .Select(s => Row(s, false))
            .OrderByDescending(r => r.Schedule.EffectiveTo).ThenBy(r => r.TeacherName)
            .ToList();

        var until = Today.AddDays(UpcomingDays);
        OneOffs = (await _db.ClassSessions.AsNoTracking()
                .Include(s => s.RescheduledFrom)
                .Where(s => s.ScheduleId == null && s.Date >= Today && s.Date <= until &&
                            (TeacherId == null || s.TeacherId == TeacherId))
                .OrderBy(s => s.Date).ThenBy(s => s.StartTime)
                .ToListAsync())
            .Select(s => new ClassRow(s, Name(s.TeacherId))).ToList();

        Closures = await _db.SchoolClosures.AsNoTracking()
            .Where(c => c.Date >= Today.AddDays(-30))
            .OrderBy(c => c.Date)
            .Select(c => new ClosureRow(c, _db.ClassSessions.Count(s => s.ClosureId == c.Id)))
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostEndAsync(int id, string? lastDate, string? teacher)
    {
        var date = ParseDate(lastDate);
        if (date is null)
        {
            TempData["ErrorMessage"] = "Choose the last date the class runs.";
            return RedirectToPage(new { teacher });
        }
        var result = await Sessions.EndScheduleAsync(id, date.Value);
        Flash(result, date.Value < Clock.Today
            ? "Weekly class deactivated. Classes already recorded are kept."
            : $"Weekly class deactivated after {date.Value:d MMM yyyy}. Classes already recorded are kept.");
        if (result.Ok)
            await _log.RecordAsync(ActorId, "schedule.deactivated", "TeachingSchedule", id.ToString(),
                $"Deactivated a weekly class after {date.Value:yyyy-MM-dd}.");
        return RedirectToPage(new { teacher });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, string? teacher)
    {
        var (result, counts, s) = await Sessions.DeleteScheduleAsync(id);
        if (result.Ok && counts is not null && s is not null)
        {
            await _log.RecordAsync(ActorId, "schedule.deleted", "TeachingSchedule", id.ToString(),
                $"Deleted weekly class “{s.Label ?? "no label"}” ({s.DayOfWeek}s {s.StartTime:HH:mm}–{s.EndTime:HH:mm}, teacher {s.TeacherId}): " +
                $"{counts.Versions} version(s), {counts.Lessons} class(es), {counts.Recorded} with recorded attendance.");
            Flash(result, counts.Lessons == 0
                ? "Weekly class deleted."
                : $"Weekly class deleted, with {counts.Lessons} class{(counts.Lessons == 1 ? "" : "es")} and their attendance.");
        }
        else Flash(result, "");
        return RedirectToPage(new { teacher });
    }

    public async Task<IActionResult> OnPostReactivateAsync(int id, string? fromDate, string? teacher)
    {
        var date = ParseDate(fromDate);
        if (date is null)
        {
            TempData["ErrorMessage"] = "Choose the date the class starts again.";
            return RedirectToPage(new { teacher, past = true });
        }
        var result = await Sessions.ReactivateScheduleAsync(id, date.Value, ActorId);
        if (result.Ok)
            await _log.RecordAsync(ActorId, "schedule.reactivated", "TeachingSchedule", result.Id?.ToString(),
                $"Reactivated weekly class {id} from {date.Value:yyyy-MM-dd}.");
        Flash(result, $"Weekly class active again from {date.Value:d MMM yyyy}.");
        return RedirectToPage(new { teacher, past = !result.Ok });
    }

    public async Task<IActionResult> OnPostRemoveOneOffAsync(int id, string? teacher)
    {
        var result = await Sessions.RemoveOneOffAsync(id);
        Flash(result, "One-off class removed.");
        return RedirectToPage(new { teacher });
    }

    public async Task<IActionResult> OnPostAddClosureAsync(string? teacher)
    {
        if (ClosureDate is null)
        {
            TempData["ErrorMessage"] = "Choose the date the school is closed.";
            return RedirectToPage(new { teacher });
        }
        var result = await Sessions.AddClosureAsync(ClosureDate.Value, ClosureName ?? "", ActorId);
        Flash(result, $"{ClosureDate.Value:dddd d MMMM yyyy} marked as a school closure. Pending classes that day are now \"School cancelled\".");
        return RedirectToPage(new { teacher });
    }

    public async Task<IActionResult> OnPostRemoveClosureAsync(int id, string? teacher)
    {
        var result = await Sessions.RemoveClosureAsync(id, ActorId);
        Flash(result, "Closure removed. Classes it cancelled are pending again, and the change is in their history.");
        return RedirectToPage(new { teacher });
    }
}
