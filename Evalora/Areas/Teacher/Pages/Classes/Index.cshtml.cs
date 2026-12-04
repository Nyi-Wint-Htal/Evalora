using System.Security.Claims;
using Evalora.Data;
using Evalora.Models.Teaching;
using Evalora.Services;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages.Classes;

/// <summary>The signed-in teacher's classes and their codes. Every handler is scoped to the owner.</summary>
[Authorize(Roles = "Teacher")]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly StudentClassService _classes;

    public IndexModel(EvaloraDbContext db, StudentClassService classes, SchoolClock clock)
    {
        _db = db;
        _classes = classes;
        Clock = clock;
    }

    public SchoolClock Clock { get; }

    public sealed record ClassRow(int Id, string Name, int? LevelId, string? LevelName, string Code, string CodeDisplay, bool IsActive, DateTime CreatedAt, DateTime CodeChangedAt, int Submissions, int Attempts)
    {
        public string ShownCode => string.IsNullOrEmpty(CodeDisplay) ? Code : CodeDisplay;
    }
    public sealed record LevelOption(int Id, string Name);

    public List<ClassRow> Rows { get; private set; } = new();
    public List<LevelOption> Levels { get; private set; } = new();

    [BindProperty] public string? Name { get; set; }
    [BindProperty] public int? LevelId { get; set; }
    [BindProperty] public string? Code { get; set; }

    // A weekly lesson (create form, or "Add weekly lesson" on a class).
    [BindProperty] public List<DayOfWeek> Days { get; set; } = new();
    [BindProperty] public TimeOnly? Start { get; set; }
    [BindProperty] public TimeOnly? End { get; set; }
    [BindProperty] public DateOnly? From { get; set; }

    /// <summary>Weekly lessons (running or upcoming) per class.</summary>
    public Dictionary<int, List<TeachingSchedule>> WeeklyTimes { get; private set; } = new();

    /// <summary>Weekly lessons with recorded attendance: only admins can change them.</summary>
    public HashSet<int> LockedTimes { get; private set; } = new();

    /// <summary>Class whose "Add weekly lesson" form failed, to reopen it.</summary>
    public int? FailedTimeFormId { get; private set; }
    public string? TimeError { get; private set; }
    public string? CreateTimeError { get; private set; }

    private bool AnyTimeGiven => Days.Count > 0 || Start is not null || End is not null;

    /// <summary>Which class's edit form failed validation (to reopen it), 0 for the create form.</summary>
    public int? FailedFormId { get; private set; }
    public string? FormError { get; private set; }

    /// <summary>Which field <see cref="FormError"/> belongs to (Name, Code or LevelId).</summary>
    public string? FormErrorField { get; private set; }

    private string TeacherId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        // A weekly lesson is optional, but if started it must be complete.
        string? timeProblem = !AnyTimeGiven ? null
            : Days.Count == 0 ? "Choose the days of the weekly lesson, or leave the lesson empty."
            : Start is null || End is null ? "Enter the start and end time of the weekly lesson."
            : End <= Start ? "The lesson must end after it starts."
            : From is DateOnly f && StudentClassService.BackdateProblem(f, Clock.Today) is string past ? past
            : null;
        if (timeProblem is not null)
        {
            FailedFormId = 0;
            CreateTimeError = timeProblem;
            await LoadAsync();
            return Page();
        }

        var result = await _classes.CreateAsync(TeacherId, Name, LevelId, Code);
        if (!result.Ok)
        {
            FailedFormId = 0;
            FormError = result.Error;
            FormErrorField = result.Field ?? StudentClassService.FieldName;
            await LoadAsync();
            return Page();
        }
        var created = result.Class!;
        TempData["SuccessMessage"] = $"Class “{created.Name}” created with the code {StudentClassService.Format(created)}.";
        if (AnyTimeGiven)
        {
            var time = await _classes.AddWeeklyTimeAsync(TeacherId, created.Id, Days, Start, End, From);
            if (time.Ok)
                TempData["SuccessMessage"] += Days.Distinct().Count() == 1
                    ? " Its weekly lesson is now in the teaching timetable."
                    : $" Its weekly lessons ({StudentClassService.DayList(Days)}) are now in the teaching timetable.";
            else
                TempData["ErrorMessage"] = $"The class was created, but its weekly lesson wasn't added: {time.Error} Add it from the class card.";
        }
        return RedirectToPage(null, null, null, $"class-{created.Id}");
    }

    public async Task<IActionResult> OnPostUpdateAsync(int id)
    {
        var result = await _classes.UpdateAsync(TeacherId, id, Name, LevelId, Code);
        if (result.Class is null) return NotFound();
        if (!result.Ok)
        {
            FailedFormId = id;
            FormError = result.Error;
            FormErrorField = result.Field ?? StudentClassService.FieldName;
            await LoadAsync();
            return Page();
        }
        TempData["SuccessMessage"] = $"Class “{result.Class.Name}” saved.";
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    public Task<IActionResult> OnPostDeactivateAsync(int id) => SetActiveAsync(id, false);
    public Task<IActionResult> OnPostActivateAsync(int id) => SetActiveAsync(id, true);

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var (outcome, attempts, name) = await _classes.DeleteAsync(TeacherId, id);
        switch (outcome)
        {
            case StudentClassService.DeleteOutcome.NotFound:
                return NotFound();
            case StudentClassService.DeleteOutcome.HasSubmissions:
                TempData["ErrorMessage"] = $"“{name}” can't be deleted because students have used it ({attempts} attempt{(attempts == 1 ? "" : "s")}). Deactivate it instead: its results stay in this class.";
                return RedirectToPage(null, null, null, $"class-{id}");
            default:
                TempData["SuccessMessage"] = $"“{name}” deleted.";
                return RedirectToPage();
        }
    }

    private async Task<IActionResult> SetActiveAsync(int id, bool active)
    {
        var result = await _classes.SetActiveAsync(TeacherId, id, active);
        if (!result.Ok) return NotFound();
        TempData["SuccessMessage"] = active
            ? $"“{result.Class!.Name}” is active. Students can use its code again."
            : $"“{result.Class!.Name}” is deactivated. Its code no longer starts new attempts, and its weekly lessons end after today.";
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    public async Task<IActionResult> OnPostAddTimeAsync(int id)
    {
        if (Start is TimeOnly st && End is TimeOnly en && en <= st)
        {
            FailedTimeFormId = id;
            TimeError = "The lesson must end after it starts.";
            await LoadAsync();
            return Page();
        }
        var result = await _classes.AddWeeklyTimeAsync(TeacherId, id, Days, Start, End, From);
        if (result.Class is null) return NotFound();
        if (!result.Ok)
        {
            FailedTimeFormId = id;
            TimeError = result.Error;
            await LoadAsync();
            return Page();
        }
        TempData["SuccessMessage"] = Days.Distinct().Count() == 1
            ? $"Weekly lesson added for “{result.Class.Name}”. It appears in the teaching timetable and daily attendance."
            : $"Weekly lessons on {StudentClassService.DayList(Days)} added for “{result.Class.Name}”. They appear in the teaching timetable and daily attendance.";
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    public async Task<IActionResult> OnPostRemoveTimeAsync(int id, int scheduleId)
    {
        switch (await _classes.RemoveWeeklyTimeAsync(TeacherId, scheduleId))
        {
            case StudentClassService.RemoveOutcome.NotFound:
                return NotFound();
            case StudentClassService.RemoveOutcome.AlreadyStarted:
                TempData["ErrorMessage"] = "This weekly lesson already has recorded attendance, so it can't be removed here. Ask an admin to change or deactivate it.";
                break;
            default:
                TempData["SuccessMessage"] = "Weekly lesson removed from the timetable.";
                break;
        }
        return RedirectToPage(null, null, null, $"class-{id}");
    }

    private async Task LoadAsync()
    {
        Rows = await _classes.OwnedBy(TeacherId).AsNoTracking()
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.Name)
            .Select(c => new ClassRow(c.Id, c.Name, c.LevelId, c.Level != null ? c.Level.Name : null, c.Code, c.CodeDisplay, c.IsActive, c.CreatedAt, c.CodeChangedAt,
                c.Attempts.Count(a => a.IsCompleted && a.SubmittedAt != null), c.Attempts.Count()))
            .ToListAsync();
        var times = await _classes.CurrentWeeklyTimesAsync(TeacherId);
        WeeklyTimes = times.GroupBy(x => x.StudentClassId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        LockedTimes = await _classes.LockedWeeklyTimesAsync(times);
        Levels = await _db.Levels.AsNoTracking().Where(l => l.IsActive).OrderBy(l => l.Name)
            .Select(l => new LevelOption(l.Id, l.Name)).ToListAsync();
        // A class may sit on a level that was later retired: keep it selectable.
        foreach (var r in Rows.Where(r => r.LevelId is int l && Levels.All(x => x.Id != l)))
            Levels.Add(new LevelOption(r.LevelId!.Value, r.LevelName + " (inactive)"));
    }
}
