using System.Security.Cryptography;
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
    // No 0/O, 1/I/L: codes are read aloud and copied from a board.
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int CodeLength = 8;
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
    // Codes
    // ------------------------------------------------------------------

    /// <summary>8 characters from a 31-symbol alphabet (about 40 bits), from a cryptographic RNG.</summary>
    public static string GenerateCode() =>
        new(Enumerable.Range(0, CodeLength).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

    /// <summary>Upper-cases and removes spaces and dashes. Returns null unless the result could be a code.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var code = new string(input.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        return code.Length == CodeLength && code.All(c => Alphabet.Contains(c)) ? code : null;
    }

    public static string Format(string code) =>
        code.Length == CodeLength ? $"{code[..4]}-{code[4..]}" : code;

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

        var found = await _db.StudentClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code);
        if (found is null || found.TeacherId != link.TeacherId) return (null, Problem.NotFound);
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

    public sealed record Result(bool Ok, string? Error = null, StudentClass? Class = null);

    private async Task<string?> ValidateAsync(string teacherId, string? name, int? levelId, int? exceptId)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return "Enter a class name.";
        if (name.Length > NameMaxLength) return $"Use at most {NameMaxLength} characters.";
        var lower = name.ToLowerInvariant();
        if (await OwnedBy(teacherId).AnyAsync(c => c.Id != exceptId && c.Name.ToLower() == lower))
            return "You already have a class with this name.";
        if (levelId is int l && !await _db.Levels.AnyAsync(x => x.Id == l)) return "Choose a level from the list.";
        return null;
    }

    public async Task<Result> CreateAsync(string teacherId, string? name, int? levelId)
    {
        if (await ValidateAsync(teacherId, name, levelId, null) is string error) return new Result(false, error);
        var now = _time.GetUtcNow().UtcDateTime;
        var cls = new StudentClass { TeacherId = teacherId, Name = name!.Trim(), LevelId = levelId, IsActive = true, CreatedAt = now, CodeChangedAt = now };
        _db.StudentClasses.Add(cls);
        try
        {
            await SaveWithFreshCodeAsync(cls);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Same name created at the same moment (double submit).
            _db.ChangeTracker.Clear();
            return new Result(false, "You already have a class with this name.");
        }
        return new Result(true, Class: cls);
    }

    public async Task<Result> UpdateAsync(string teacherId, int classId, string? name, int? levelId)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        if (await ValidateAsync(teacherId, name, levelId, classId) is string error) return new Result(false, error, cls);
        var renamed = cls.Name != name!.Trim();
        cls.Name = name!.Trim();
        cls.LevelId = levelId;
        await using var tx = await _db.Database.BeginTransactionAsync();
        await _db.SaveChangesAsync();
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

    public async Task<Result> SetActiveAsync(string teacherId, int classId, bool active)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        cls.IsActive = active;
        await _db.SaveChangesAsync();
        return new Result(true, Class: cls);
    }

    /// <summary>Issues a new code. The old code stops working; past attempts keep the class (by id).</summary>
    public async Task<Result> RegenerateAsync(string teacherId, int classId)
    {
        var cls = await OwnedBy(teacherId).FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        cls.CodeChangedAt = _time.GetUtcNow().UtcDateTime;
        await SaveWithFreshCodeAsync(cls);
        return new Result(true, Class: cls);
    }

    // A new random code; on the (astronomically rare) unique-index collision,
    // draw again. The unique index is the guarantee, not the pre-check.
    private async Task SaveWithFreshCodeAsync(StudentClass cls)
    {
        for (var attempt = 0; ; attempt++)
        {
            string code;
            do { code = GenerateCode(); } while (await _db.StudentClasses.AnyAsync(c => c.Code == code && c.Id != cls.Id));
            cls.Code = code;
            try
            {
                await _db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException ex) when (attempt < 5 &&
                ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: var name } &&
                name is not null && name.Contains("Code", StringComparison.Ordinal))
            {
                // Retry with another code.
            }
        }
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
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartTime)
            .ToListAsync();
    }

    /// <summary>
    /// Adds a weekly lesson of the class to the teaching timetable, so its
    /// classes appear in Daily attendance without an admin entering them.
    /// Teachers can only start it today or later (no back-dated obligations).
    /// </summary>
    public async Task<Result> AddWeeklyTimeAsync(string teacherId, int classId, DayOfWeek? day, TimeOnly? start, TimeOnly? end, DateOnly? from)
    {
        var cls = await OwnedBy(teacherId).AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
        if (cls is null) return new Result(false);
        if (day is null) return new Result(false, "Choose a day.", cls);
        if (start is null || end is null) return new Result(false, "Enter the start and end time.", cls);
        var first = from ?? _clock.Today;
        if (first < _clock.Today) return new Result(false, "The first lesson can be today at the earliest.", cls);

        var result = await _sessions.AddScheduleAsync(teacherId, day.Value, start.Value, end.Value, cls.Name, null, first, null, teacherId, cls.Id);
        if (!result.Ok) return new Result(false, result.Error, cls);
        await _log.RecordAsync(teacherId, "class.timetable-added", "TeachingSchedule", result.Id?.ToString(),
            $"Added weekly lesson for class “{cls.Name}”: {day}s {start:HH:mm}–{end:HH:mm} from {first:yyyy-MM-dd}.");
        return new Result(true, Class: cls);
    }

    public enum RemoveOutcome { Removed, NotFound, AlreadyStarted }

    /// <summary>
    /// Removes a weekly lesson the class doesn't need, but only before its
    /// first lesson has taken place. After that, ending or changing it is an
    /// admin task, so attendance obligations can't disappear unnoticed.
    /// </summary>
    public async Task<RemoveOutcome> RemoveWeeklyTimeAsync(string teacherId, int scheduleId)
    {
        var schedule = await _db.TeachingSchedules.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == scheduleId && x.TeacherId == teacherId && x.StudentClassId != null &&
                                      x.StudentClass!.TeacherId == teacherId);
        if (schedule is null) return RemoveOutcome.NotFound;
        if (!CanTeacherRemove(schedule, _clock.Today)) return RemoveOutcome.AlreadyStarted;
        if (await _db.ClassSessions.AnyAsync(x => x.ScheduleId == scheduleId && (x.Status != ClassStatus.Pending || x.AuditEntries.Any())))
            return RemoveOutcome.AlreadyStarted;

        await using var tx = await _db.Database.BeginTransactionAsync();
        await _db.ClassSessions.Where(x => x.ScheduleId == scheduleId).ExecuteDeleteAsync();
        await _db.TeachingSchedules.Where(x => x.Id == scheduleId).ExecuteDeleteAsync();
        _log.Add(teacherId, "class.timetable-removed", "TeachingSchedule", scheduleId.ToString(),
            $"Removed weekly lesson “{schedule.Label}”: {schedule.DayOfWeek}s {schedule.StartTime:HH:mm}–{schedule.EndTime:HH:mm} before its first lesson.");
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return RemoveOutcome.Removed;
    }

    /// <summary>True while the first lesson of the slot is still in the future.</summary>
    public static bool CanTeacherRemove(TeachingSchedule s, DateOnly today) =>
        FirstLesson(s) > today && s.ReplacesScheduleId is null;

    /// <summary>Date of the slot's first lesson (its first matching weekday).</summary>
    public static DateOnly FirstLesson(TeachingSchedule s)
    {
        var first = s.EffectiveFrom;
        while (first.DayOfWeek != s.DayOfWeek) first = first.AddDays(1);
        return first;
    }
}
