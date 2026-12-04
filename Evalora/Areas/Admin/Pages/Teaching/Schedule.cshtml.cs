using Evalora.Data;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Teaching;

public class ScheduleModel : TeachingPageModel
{
    private readonly EvaloraDbContext _db;

    public ScheduleModel(EvaloraDbContext db, ClassSessionService sessions, SchoolClock clock) : base(sessions, clock) => _db = db;

    public record WeeklyRow(TeachingSchedule Schedule, string TeacherName, bool Upcoming);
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
        Weekly = schedules.Where(s => s.EffectiveTo == null || s.EffectiveTo >= Today)
            .Select(s => new WeeklyRow(s, Name(s.TeacherId), s.EffectiveFrom > Today))
            .OrderBy(r => Array.IndexOf(Week, r.Schedule.DayOfWeek)).ThenBy(r => r.Schedule.StartTime).ThenBy(r => r.TeacherName)
            .ToList();
        Past = schedules.Where(s => s.EffectiveTo != null && s.EffectiveTo < Today)
            .Select(s => new WeeklyRow(s, Name(s.TeacherId), false))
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
            ? "Weekly class ended. Classes already recorded are kept."
            : $"Weekly class ends after {date.Value:d MMM yyyy}. Classes already recorded are kept.");
        return RedirectToPage(new { teacher });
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
