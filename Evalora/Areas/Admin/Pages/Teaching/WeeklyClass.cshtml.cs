using System.ComponentModel.DataAnnotations;
using Evalora.Data;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Teaching;

public class WeeklyClassModel : TeachingPageModel
{
    private readonly EvaloraDbContext _db;

    public WeeklyClassModel(EvaloraDbContext db, ClassSessionService sessions, SchoolClock clock) : base(sessions, clock) => _db = db;

    public class InputModel
    {
        [Required(ErrorMessage = "Choose a teacher.")]
        public string? TeacherId { get; set; }

        /// <summary>The day, when changing an existing weekly class.</summary>
        public DayOfWeek? Day { get; set; }

        /// <summary>One or more days, when adding: each becomes its own weekly class.</summary>
        public List<DayOfWeek> Days { get; set; } = new();

        [Required(ErrorMessage = "Enter a start time.")]
        public TimeOnly? Start { get; set; }

        [Required(ErrorMessage = "Enter an end time.")]
        public TimeOnly? End { get; set; }

        [StringLength(100)]
        public string? Label { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }

        [Required(ErrorMessage = "Choose the first date.")]
        public DateOnly? From { get; set; }

        public DateOnly? To { get; set; }

        /// <summary>Optional: the teacher's class (with a class code) these lessons are for.</summary>
        public int? StudentClassId { get; set; }
    }

    public sealed record ClassOption(int Id, string Name, string TeacherId, string TeacherName, bool IsActive);

    /// <summary>Teachers' classes, for linking a weekly class to one.</summary>
    public List<ClassOption> ClassOptions { get; private set; } = new();

    [BindProperty] public InputModel Input { get; set; } = new();

    public TeachingSchedule? Existing { get; private set; }

    /// <summary>The same class on other days, offered under "Also change".</summary>
    public List<TeachingSchedule> OtherDays { get; private set; } = new();

    /// <summary>Other days to change together with this one.</summary>
    [BindProperty] public List<int> AlsoChange { get; set; } = new();
    public bool HasStarted { get; private set; }
    public int RecordedClasses { get; private set; }
    private List<string> ChangedOtherDays { get; set; } = new();

    private async Task<bool> LoadAsync(int? id)
    {
        await LoadTeachersAsync();
        ClassOptions = await _db.StudentClasses.AsNoTracking()
            .OrderBy(c => c.Teacher.FullName).ThenBy(c => c.Name)
            .Select(c => new ClassOption(c.Id, c.Name, c.TeacherId, c.Teacher.FullName, c.IsActive))
            .ToListAsync();
        if (id is null) return true;
        Existing = await _db.TeachingSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (Existing is null || (Existing.EffectiveTo is DateOnly to && to < Clock.Today)) return false;
        HasStarted = Existing.EffectiveFrom <= Clock.Today;
        OtherDays = await Sessions.OtherDaysAsync(Existing);
        RecordedClasses = await _db.ClassSessions.CountAsync(s => s.ScheduleId == id && s.Status != ClassStatus.Pending);
        // A teacher deactivated since stays selectable for this class only.
        if (Teachers.All(t => t.Id != Existing.TeacherId))
        {
            var all = await Sessions.TeachersAsync(includeInactive: true);
            if (all.FirstOrDefault(t => t.Id == Existing.TeacherId) is { } former) Teachers.Add(former);
        }
        return true;
    }

    public async Task<IActionResult> OnGetAsync(int? id, string? teacher)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (Existing is { } s)
        {
            Input = new InputModel
            {
                TeacherId = s.TeacherId, Day = s.DayOfWeek, Start = s.StartTime, End = s.EndTime,
                Label = s.Label, Notes = s.Notes, To = s.EffectiveTo, StudentClassId = s.StudentClassId,
                From = HasStarted ? Clock.Today : s.EffectiveFrom
            };
            AlsoChange = OtherDays.Select(o => o.Id).ToList();
        }
        else
        {
            Input = new InputModel { TeacherId = ValidTeacher(teacher), From = Clock.Today };
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (Existing is null && Input.Days.Count == 0)
            ModelState.AddModelError("Input.Days", "Choose at least one day.");
        if (Existing is not null && Input.Day is null)
            ModelState.AddModelError("Input.Day", "Choose a day.");
        if (Input.Start is TimeOnly st && Input.End is TimeOnly en && en <= st)
            ModelState.AddModelError("Input.End", "The end time must be after the start time.");
        if (Input.From is DateOnly f && Input.To is DateOnly t && t < f)
            ModelState.AddModelError("Input.To", "The last date must be on or after the first date.");
        if (Existing is not null && HasStarted && Input.From is DateOnly cf && cf < Clock.Today)
            ModelState.AddModelError("Input.From", "Changes can start today at the earliest, so past classes keep their details.");
        if (!ModelState.IsValid) return Page();
        ChangedOtherDays = OtherDays.Where(o => AlsoChange.Contains(o.Id)).Select(o => o.DayOfWeek.ToString()).ToList();

        ServiceResult result = Existing is null
            ? (await Sessions.AddSchedulesAsync(Input.TeacherId!, Input.Days, Input.Start!.Value, Input.End!.Value,
                Input.Label, Input.Notes, Input.From!.Value, Input.To, ActorId, Input.StudentClassId)).Result
            : await Sessions.EditSchedulesAsync(Existing.Id, AlsoChange, Input.TeacherId!, Input.Day!.Value, Input.Start!.Value, Input.End!.Value,
                Input.Label, Input.Notes, Input.From!.Value, Input.To, ActorId, Input.StudentClassId);
        if (!result.Ok)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            return Page();
        }
        var dayCount = Input.Days.Distinct().Count();
        TempData["SuccessMessage"] = Existing is null
            ? dayCount == 1
                ? "Weekly class added. It now appears in Daily attendance on each matching day."
                : $"Weekly classes added on {Services.StudentClassService.DayList(Input.Days)}. They now appear in Daily attendance on each matching day."
            : (HasStarted ? $"Weekly class changed from {Input.From:d MMM yyyy}. Earlier classes keep their original details." : "Weekly class updated.") +
              (ChangedOtherDays.Count > 0 ? $" Also changed: {string.Join(", ", ChangedOtherDays)}." : "");
        return RedirectToPage("/Teaching/Schedule");
    }
}
