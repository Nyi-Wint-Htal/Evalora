using Evalora.Data;
using Evalora.Models;
using Evalora.Models.Teaching;
using Evalora.Services.Accounts;
using Evalora.Services.Teaching;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Evalora.Services;

/// <summary>
/// Teachers' classes and their codes. Every teacher-side method is scoped to
/// the signed-in teacher's own classes; the student side only ever resolves a
/// typed code against the assessment link the student opened.
/// </summary>
public class StudentClassService
{
    public const int NameMaxLength = 100;

    private readonly EvaloraDbContext _db;
    private readonly TimeProvider _time;
    private readonly ClassSessionService _sessions;
    private readonly SchoolClock _clock;
    private readonly ActivityLog _log;

    public StudentClassService(EvaloraDbContext db, TimeProvider time, ClassSessionService sessions, SchoolClock clock, ActivityLog log)
    {
        _db = db;
        _time = time;
        _sessions = sessions;
        _clock = clock;
        _log = log;
    }

    // ------------------------------------------------------------------
    // Codes: the school's own class codes, entered by the teacher
    // ------------------------------------------------------------------

    public const int CodeMinLength = 3;      // letters and digits in the code
    public const int CodeMaxLength = 32;     // letters and digits in the code
    public const int CodeDisplayMaxLength = 40;
    private const string CodePunctuation = " -./_";

    /// <summary>
    /// Matching key of a code: letters and digits only, upper-cased, so
    /// "m3-1", "M3 1" and "M.3/1" are the same code. Null when the input
    /// can't be a code.
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var key = new string(input.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return key.Length is >= CodeMinLength and <= CodeMaxLength ? key : null;
    }

    /// <summary>The code as it will be shown: trimmed, inner spaces collapsed.</summary>
    public static string CleanDisplay(string input) =>
        string.Join(' ', input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>What is wrong with a code a teacher typed, or null if it can be used.</summary>
    public static string? CodeProblem(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "Enter the class code your school uses for this class.";
        var display = CleanDisplay(input);
        if (display.Length > CodeDisplayMaxLength) return $"Use at most {CodeDisplayMaxLength} characters.";
        if (display.Any(c => !char.IsLetterOrDigit(c) && !CodePunctuation.Contains(c)))
            return "Use letters, numbers, spaces and - . / _ only.";
        var key = new string(display.Where(char.IsLetterOrDigit).ToArray());
        if (key.Length < CodeMinLength) return $"Use at least {CodeMinLength} letters or numbers.";
        if (key.Length > CodeMaxLength) return $"Use at most {CodeMaxLength} letters or numbers.";
        return null;
    }

    public static string Format(StudentClass cls) => string.IsNullOrEmpty(cls.CodeDisplay) ? cls.Code : cls.CodeDisplay;

    // ------------------------------------------------------------------
    // Student side
    // ------------------------------------------------------------------

    public enum Problem { None, Missing, NotFound, Inactive, NotForThisAssessment, DoesNotMatchAttempt }

    public static string Message(Problem problem) => problem switch
    {
        Problem.Missing => "Enter your class code.",
        Problem.Inactive => "This class code is no longer active. Ask your teacher for the current code.",
        Problem.NotForThisAssessment => "This class code can't be used for this assessment. Check with your teacher.",
        Problem.DoesNotMatchAttempt => "This isn't the class code you started this assessment with.",
        // One message for unknown codes and codes of other teachers, so the
        // form never reveals that a code exists elsewhere.
        _ => "We couldn't find that class code for this assessment. Check the code with your teacher."
    };

    /// <summary>
    /// Resolves a typed code for a new attempt on <paramref name="link"/>. The
    /// class must belong to the link's teacher, be active, and (if it has a
    /// level) match the assessment's level. Nothing from the student but the
    /// code itself is trusted.
    /// </summary>
    public async Task<(StudentClass? Class, Problem Problem)> ResolveForNewAttemptAsync(string? input, TeacherAssessment link, Test test)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, Problem.Missing);
        if (Normalize(input) is not string code) return (null, Problem.NotFound);

        // Only the link's teacher's classes: other teachers may use the same code.
        var found = await _db.StudentClasses.AsNoTracking()
            .FirstOrDefaultAsync(c => c.TeacherId == link.TeacherId && c.Code == code);
        if (found is null) return (null, Problem.NotFound);
        if (!found.IsActive) return (null, Problem.Inactive);
        if (found.LevelId is int level && level != test.LevelId) return (null, Problem.NotForThisAssessment);
        return (found, Problem.None);
    }

    /// <summary>
    /// For resuming an unfinished attempt. If it already has a class, the
    /// code must be that class's current code (even if the class was since
    /// deactivated, so a student isn't locked out mid-assessment). An attempt
    /// started before class codes existed takes the class of a valid code.
    /// </summary>
    public async Task<(StudentClass? Class, Problem Problem)> ResolveForResumeAsync(string? input, TestAttempt attempt, TeacherAssessment link, Test test)
    {
        if (attempt.StudentClassId is not int classId) return await ResolveForNewAttemptAsync(input, link, test);
        if (string.IsNullOrWhiteSpace(input)) return (null, Problem.Missing);
        var current = await _db.StudentClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
        return current is not null && Normalize(input) == current.Code ? (current, Problem.None) : (null, Problem.DoesNotMatchAttempt);
    }

    // ------------------------------------------------------------------
    // Teacher side (always scoped to the owner)
    // ------------------------------------------------------------------

    public IQueryable<StudentClass> OwnedBy(string teacherId) =>
        _db.StudentClasses.Where(c => c.TeacherId == teacherId);

    /// <summary>Outcome of a teacher action. <c>Field</c> names the form field an error belongs to.</summary>
    public sealed record Result(bool Ok, string? Error = null, StudentClass? Class = null, string? Field = null);

    public const string FieldName = "Name";
    public const string FieldCode = "Code";
    public const string FieldLevel = "LevelId";

    private async Task<Result?> ValidateAsync(string teacherId, string? name, int? levelId, string? code, int? exceptId)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return new Result(false, "Enter a class name.", Field: FieldName);
        if (name.Length > NameMaxLength) return new Result(false, $"Use at most {NameMaxLength} characters.", Field: FieldName);
        var lower = name.ToLowerInvariant();
        if (await OwnedBy(teacherId).AnyAsync(c => c.Id != exceptId && c.Name.ToLower() == lower))
            return new Result(false, "You already have a class with this name.", Field: FieldName);
        if (CodeProblem(code) is string codeError) return new Result(false, codeError, Field: FieldCode);
        var key = Normalize(code)!;
        if (await OwnedBy(teacherId).AnyAsync(c => c.Id != exceptId && c.Code == key))
            return new Result(false, "You already use this class code for another of your classes.", Field: FieldCode);
        if (levelId is int l && !await _db.Levels.AnyAsync(x => x.Id == l)) return new Result(false, "Choose a level from the list.", Field: FieldLevel);
        return null;
    }

    private static bool IsUniqueViolation(DbUpdateException ex, string indexPart) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: var n } &&
        n is not null && n.Contains(indexPart, StringComparison.Ordinal);

    public async Task<Result> CreateAsync(string teacherId, string? name, int? levelId, string? code)
    {
        if (await ValidateAsync(teacherId, name, levelId, code, null) is { } error) return error;
        var now = _time.GetUtcNow().UtcDateTime;
        var cls = new StudentClass
        {
            TeacherId = teacherId, Name = name!.Trim(), LevelId = levelId,
            Code = Normalize(code)!, CodeDisplay = CleanDisplay(code!),
            IsActive = true, CreatedAt = now, CodeChangedAt = now
        };
        _db.StudentClasses.Add(cls);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The same class created at the same moment (double submit).
            _db.ChangeTracker.Clear();
            return IsUniqueViolation(ex, "Code")
                ? new Result(false, "You already use this class code for another of your classes.", Field: FieldCode)
                : new Result(false, "You already have a class with this name.", Field: FieldName);
        }
        return new Result(true, Class: cls);
    }

    /// <summary>
    /// Saves name, level and code. A new code replaces the old one at once
    /// (the old code stops starting attempts); past attempts keep the class by id.
    /// </summary>
    public async Task<Result> UpdateAsync(string teacherId, int classId, string? name, int? levelId, string? code)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        if (await ValidateAsync(teacherId, name, levelId, code, classId) is { } error) return error with { Class = cls };
        var renamed = cls.Name != name!.Trim();
        var key = Normalize(code)!;
        if (cls.Code != key) cls.CodeChangedAt = _time.GetUtcNow().UtcDateTime;
        cls.Name = name!.Trim();
        cls.LevelId = levelId;
        cls.Code = key;
        cls.CodeDisplay = CleanDisplay(code!);
        await using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _db.ChangeTracker.Clear();
            return IsUniqueViolation(ex, "Code")
                ? new Result(false, "You already use this class code for another of your classes.", cls, FieldCode)
                : new Result(false, "You already have a class with this name.", cls, FieldName);
        }
        if (renamed)
        {
            // The timetable shows the class name: relabel weekly slots that are
            // still running and their classes still to come. Past classes keep
            // the name they had.
            var today = _clock.Today;
            var label = cls.Name.Length > 100 ? cls.Name[..100] : cls.Name;
            var scheduleIds = await _db.TeachingSchedules
                .Where(x => x.StudentClassId == cls.Id && (x.EffectiveTo == null || x.EffectiveTo >= today))
                .Select(x => x.Id).ToListAsync();
            await _db.TeachingSchedules.Where(x => scheduleIds.Contains(x.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Label, label));
            await _db.ClassSessions
                .Where(x => x.ScheduleId != null && scheduleIds.Contains(x.ScheduleId.Value) && x.Date >= today && x.Status == ClassStatus.Pending)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Label, label));
        }
        await tx.CommitAsync();
        return new Result(true, Class: cls);
    }

    /// <summary>
    /// Deactivating stops the code from starting new attempts and ends the
    /// class's weekly lessons after today (recorded attendance is kept).
    /// Reactivating only re-enables the code; weekly lessons are added again.
    /// </summary>
    public async Task<Result> SetActiveAsync(string teacherId, int classId, bool active)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        if (cls.IsActive == active) return new Result(true, Class: cls);
        await using var tx = await _db.Database.BeginTransactionAsync();
        cls.IsActive = active;
        var ended = active ? 0 : await EndWeeklyLessonsAsync(cls.Id);
        _log.Add(teacherId, active ? "class.reactivated" : "class.deactivated", "StudentClass", cls.Id.ToString(),
            active ? $"Reactivated class “{cls.Name}”."
                   : $"Deactivated class “{cls.Name}”" + (ended > 0 ? $" and ended {ended} weekly lesson(s) after {_clock.Today:yyyy-MM-dd}." : "."));
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new Result(true, Class: cls);
    }

    /// <summary>Ends the class's running and upcoming weekly lessons after today. Returns how many were ended.</summary>
    private async Task<int> EndWeeklyLessonsAsync(int classId)
    {
        var today = _clock.Today;
        var running = await _db.TeachingSchedules.AsNoTracking()
            .Where(x => x.StudentClassId == classId && (x.EffectiveTo == null || x.EffectiveTo > today))
            .Select(x => x.Id).ToListAsync();
        foreach (var id in running) await _sessions.EndScheduleAsync(id, today);
        return running.Count;
    }

    public enum DeleteOutcome { Deleted, NotFound, HasSubmissions }

    /// <summary>How many submitted or in-progress attempts use the class; a class with any can't be deleted.</summary>
    public Task<int> AttemptCountAsync(int classId) => _db.TestAttempts.CountAsync(a => a.StudentClassId == classId);

    /// <summary>
    /// Deletes a class that no student has used. Weekly lessons without
    /// recorded attendance are removed; lessons with recorded attendance end
    /// after today and stay in the timetable (no longer linked to the class),
    /// so attendance history is never lost. Classes with attempts must be
    /// deactivated instead, so results keep their class.
    /// </summary>
    public async Task<(DeleteOutcome Outcome, int Attempts, string? Name)> DeleteAsync(string teacherId, int classId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return (DeleteOutcome.NotFound, 0, null);
        var attempts = await AttemptCountAsync(classId);
        if (attempts > 0) return (DeleteOutcome.HasSubmissions, attempts, cls.Name);

        var today = _clock.Today;
        var schedules = await _db.TeachingSchedules.AsNoTracking().Where(x => x.StudentClassId == classId).ToListAsync();
        var removed = 0;
        var locked = await LockedWeeklyTimesAsync(schedules);
        foreach (var sc in schedules)
        {
            var untouched = !locked.Contains(sc.Id);
            if (!untouched) continue;
            await _db.ClassSessions.Where(x => x.ScheduleId == sc.Id).ExecuteDeleteAsync();
            await _db.TeachingSchedules.Where(x => x.Id == sc.Id).ExecuteDeleteAsync();
            removed++;
        }
        var ended = await EndWeeklyLessonsAsync(classId);
        var kept = await _db.TeachingSchedules.Where(x => x.StudentClassId == classId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.StudentClassId, (int?)null));

        await _db.StudentClasses.Where(c => c.Id == classId).ExecuteDeleteAsync();
        _log.Add(teacherId, "class.deleted", "StudentClass", classId.ToString(),
            $"Deleted class “{cls.Name}” ({Format(cls)}): removed {removed} weekly lesson(s) not yet started" +
            (kept > 0 ? $", kept {kept} with past lessons in the timetable ({ended} ended after {today:yyyy-MM-dd})." : "."));
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return (DeleteOutcome.Deleted, 0, cls.Name);
    }

    // ------------------------------------------------------------------
    // Weekly times: the class's lessons in the admin teaching timetable
    // ------------------------------------------------------------------

    /// <summary>The class's weekly slots that are running or still to start.</summary>
    public Task<List<TeachingSchedule>> CurrentWeeklyTimesAsync(string teacherId)
    {
        var today = _clock.Today;
        return _db.TeachingSchedules.AsNoTracking()
            .Where(x => x.TeacherId == teacherId && x.StudentClassId != null && (x.EffectiveTo == null || x.EffectiveTo >= today))
            .OrderBy(x => ((int)x.DayOfWeek + 6) % 7).ThenBy(x => x.StartTime) // Monday first
            .ToListAsync();
    }

    /// <summary>
    /// Adds a weekly lesson of the class to the teaching timetable, so its
    /// classes appear in Daily attendance without an admin entering them.
    /// It can start in the past (up to <see cref="MaxBackdateDays"/> days), for
    /// classes that were already running before the school started using Evalora.
    /// </summary>
    public async Task<Result> AddWeeklyTimeAsync(string teacherId, int classId, IReadOnlyCollection<DayOfWeek> days, TimeOnly? start, TimeOnly? end, DateOnly? from)
    {
        var cls = await OwnedBy(teacherId).AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        if (days.Count == 0) return new Result(false, "Choose at least one day.", cls);
        if (start is null || end is null) return new Result(false, "Enter the start and end time.", cls);
        var first = from ?? _clock.Today;
        if (BackdateProblem(first, _clock.Today) is string past) return new Result(false, past, cls);

        var (result, ids) = await _sessions.AddSchedulesAsync(teacherId, days, start.Value, end.Value, cls.Name, null, first, null, teacherId, cls.Id);
        if (!result.Ok) return new Result(false, result.Error, cls);
        await _log.RecordAsync(teacherId, "class.timetable-added", "TeachingSchedule", string.Join(",", ids),
            $"Added weekly lesson{(ids.Count == 1 ? "" : "s")} for class “{cls.Name}”: {DayList(days)} {start:HH:mm}–{end:HH:mm} from {first:yyyy-MM-dd}.");
        return new Result(true, Class: cls);
    }

    /// <summary>"Saturdays and Sundays", Monday first.</summary>
    public static string DayList(IEnumerable<DayOfWeek> days)
    {
        var names = days.Distinct().OrderBy(d => ((int)d + 6) % 7).Select(d => d + "s").ToList();
        return names.Count <= 1 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    /// <summary>How far back a teacher can start weekly lessons (catches typos such as a wrong year).</summary>
    public const int MaxBackdateDays = 365;

    public static string? BackdateProblem(DateOnly first, DateOnly today) =>
        first < today.AddDays(-MaxBackdateDays) ? "The first lesson can be at most a year ago." : null;

    public enum RemoveOutcome { Removed, NotFound, AlreadyStarted }

    /// <summary>
    /// Removes a weekly lesson the class doesn't need (or that was entered by
    /// mistake), with its lessons, as long as none of them has recorded
    /// attendance or history. After that, changing or ending it is an admin
    /// task, so recorded attendance can't disappear. Removals are logged.
    /// </summary>
    public async Task<RemoveOutcome> RemoveWeeklyTimeAsync(string teacherId, int scheduleId)
    {
        var schedule = await _db.TeachingSchedules.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == scheduleId && x.TeacherId == teacherId && x.StudentClassId != null &&
                                      x.StudentClass!.TeacherId == teacherId);
        if (schedule is null) return RemoveOutcome.NotFound;

        await using var tx = await _db.Database.BeginTransactionAsync();
        if ((await LockedWeeklyTimesAsync(new[] { schedule })).Contains(scheduleId)) return RemoveOutcome.AlreadyStarted;
        var lessons = await _db.ClassSessions.Where(x => x.ScheduleId == scheduleId).ExecuteDeleteAsync();
        await _db.TeachingSchedules.Where(x => x.Id == scheduleId).ExecuteDeleteAsync();
        _log.Add(teacherId, "class.timetable-removed", "TeachingSchedule", scheduleId.ToString(),
            $"Removed weekly lesson “{schedule.Label}”: {schedule.DayOfWeek}s {schedule.StartTime:HH:mm}–{schedule.EndTime:HH:mm} " +
            $"from {schedule.EffectiveFrom:yyyy-MM-dd}, with {lessons} unrecorded lesson(s).");
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return RemoveOutcome.Removed;
    }

    /// <summary>
    /// Weekly slots a teacher can no longer remove: a lesson of it has recorded
    /// attendance or history, or it is part of a version chain an admin edited.
    /// </summary>
    public async Task<HashSet<int>> LockedWeeklyTimesAsync(IEnumerable<TeachingSchedule> schedules)
    {
        var list = schedules.ToList();
        var ids = list.Select(s => s.Id).ToList();
        var locked = list.Where(s => s.ReplacesScheduleId != null).Select(s => s.Id).ToHashSet();
        locked.UnionWith(await _db.TeachingSchedules.Where(x => x.ReplacesScheduleId != null && ids.Contains(x.ReplacesScheduleId.Value))
            .Select(x => x.ReplacesScheduleId!.Value).ToListAsync());
        locked.UnionWith(await _db.ClassSessions
            .Where(x => x.ScheduleId != null && ids.Contains(x.ScheduleId.Value) &&
                        (x.Status != ClassStatus.Pending || x.ClosureId != null || x.AuditEntries.Any() || x.RescheduledTo != null))
            .Select(x => x.ScheduleId!.Value).Distinct().ToListAsync());
        return locked;
    }

    /// <summary>Date of the slot's first lesson (its first matching weekday).</summary>
    public static DateOnly FirstLesson(TeachingSchedule s)
    {
        var first = s.EffectiveFrom;
        while (first.DayOfWeek != s.DayOfWeek) first = first.AddDays(1);
        return first;
    }
}
