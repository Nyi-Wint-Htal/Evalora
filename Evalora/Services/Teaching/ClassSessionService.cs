using Evalora.Data;
using Evalora.Models;
using Evalora.Models.Teaching;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Evalora.Services.Teaching;

public record ServiceResult(bool Ok, string? Error = null, int? Id = null)
{
    public static ServiceResult Success(int? id = null) => new(true, null, id);
    public static ServiceResult Fail(string error) => new(false, error);
}

/// <summary>
/// Weekly schedules, the class occurrences generated from them, one-off and
/// replacement classes, school closures and attendance outcomes.
/// Occurrences are created on demand for the dates being viewed, at most
/// <see cref="HorizonDays"/> days ahead, and never twice (unique index).
/// Every status change writes an audit row; nothing is silently overwritten.
/// </summary>
public class ClassSessionService
{
    public const int HorizonDays = 120;
    public const int MaxRangeDays = 400;

    private readonly EvaloraDbContext _db;
    private readonly SchoolClock _clock;
    private readonly TimeProvider _time;
    private readonly UserManager<ApplicationUser> _users;

    public ClassSessionService(EvaloraDbContext db, SchoolClock clock, TimeProvider time, UserManager<ApplicationUser> users)
    {
        _db = db;
        _clock = clock;
        _time = time;
        _users = users;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public static string StatusLabel(ClassStatus s) => s switch
    {
        ClassStatus.Pending => "Pending",
        ClassStatus.Conducted => "Conducted",
        ClassStatus.TeacherAbsent => "Teacher absent",
        ClassStatus.TeacherCancelled => "Teacher cancelled",
        ClassStatus.SchoolCancelled => "School cancelled",
        ClassStatus.Rescheduled => "Rescheduled",
        _ => s.ToString()
    };

    public static bool IsActiveSlot(ClassStatus s) => s is ClassStatus.Pending or ClassStatus.Conducted or ClassStatus.TeacherAbsent;

    /// <summary>Active teacher accounts (not administrators), for pickers and the daily overview.</summary>
    public async Task<List<ApplicationUser>> TeachersAsync(bool includeInactive = false)
    {
        var teachers = await _users.GetUsersInRoleAsync(Roles.Teacher);
        var admins = (await _users.GetUsersInRoleAsync(Roles.Admin)).Select(a => a.Id).ToHashSet();
        return teachers.Where(t => !admins.Contains(t.Id) && (includeInactive || t.IsActive))
            .OrderBy(t => t.FullName).ToList();
    }

    public async Task<bool> IsTeacherAsync(string? id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        var user = await _users.FindByIdAsync(id);
        return user is not null && await _users.IsInRoleAsync(user, Roles.Teacher) && !await _users.IsInRoleAsync(user, Roles.Admin);
    }

    // ------------------------------------------------------------------
    // Occurrences
    // ------------------------------------------------------------------

    /// <summary>Creates any missing occurrences of weekly schedules between the dates, then applies school closures.</summary>
    public async Task EnsureOccurrencesAsync(DateOnly from, DateOnly to)
    {
        var horizon = _clock.Today.AddDays(HorizonDays);
        if (to > horizon) to = horizon;
        if (from < to.AddDays(-MaxRangeDays)) from = to.AddDays(-MaxRangeDays);
        if (from > to) return;

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO evalora."ClassSessions"
                ("TeacherId", "Date", "StartTime", "EndTime", "Label", "Origin", "ScheduleId", "Status", "CreatedAt")
            SELECT s."TeacherId", d.day::date, s."StartTime", s."EndTime", s."Label", 0, s."Id", 0, now()
            FROM evalora."TeachingSchedules" s
            CROSS JOIN generate_series({from}::date, {to}::date, interval '1 day') AS d(day)
            WHERE EXTRACT(DOW FROM d.day) = s."DayOfWeek"
              AND d.day::date >= s."EffectiveFrom"
              AND (s."EffectiveTo" IS NULL OR d.day::date <= s."EffectiveTo")
            ON CONFLICT ("ScheduleId", "Date") WHERE "ScheduleId" IS NOT NULL DO NOTHING
            """);

        await ApplyClosuresAsync(from, to);
    }

    private async Task ApplyClosuresAsync(DateOnly from, DateOnly to)
    {
        var closures = await _db.SchoolClosures.Where(c => c.Date >= from && c.Date <= to).ToListAsync();
        if (closures.Count == 0) return;
        foreach (var closure in closures)
        {
            var sessions = await _db.ClassSessions
                .Where(s => s.Date == closure.Date && s.Status == ClassStatus.Pending && s.ClosureId == null)
                .ToListAsync();
            foreach (var s in sessions)
            {
                Change(s, ClassStatus.SchoolCancelled, $"School closed: {closure.Name}", closure.CreatedById);
                s.ClosureId = closure.Id;
            }
        }
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request applied the closure at the same moment; its changes stand.
            _db.ChangeTracker.Clear();
        }
    }

    private void Change(ClassSession s, ClassStatus to, string? note, string actorId)
    {
        var now = UtcNow;
        _db.AttendanceAudits.Add(new AttendanceAudit
        {
            ClassSessionId = s.Id,
            FromStatus = s.Status,
            ToStatus = to,
            ChangedById = actorId,
            ChangedAt = now,
            Note = note
        });
        s.Status = to;
        s.StatusNote = note;
        s.StatusChangedAt = now;
        s.StatusChangedById = actorId;
    }

    public IQueryable<ClassSession> SessionsBetween(DateOnly from, DateOnly to) =>
        _db.ClassSessions.Where(s => s.Date >= from && s.Date <= to);

    // ------------------------------------------------------------------
    // Conflicts
    // ------------------------------------------------------------------

    private static bool Overlaps(TimeOnly aStart, TimeOnly aEnd, TimeOnly bStart, TimeOnly bEnd) => aStart < bEnd && bStart < aEnd;

    private static string Range(TimeOnly s, TimeOnly e) => $"{s:HH\\:mm}–{e:HH\\:mm}";

    /// <summary>An overlapping class for the teacher on that date, ignoring rescheduled or cancelled ones.</summary>
    public async Task<string?> SessionConflictAsync(string teacherId, DateOnly date, TimeOnly start, TimeOnly end, int? ignoreId = null)
    {
        await EnsureOccurrencesAsync(date, date);
        var clash = (await _db.ClassSessions.AsNoTracking()
                .Where(s => s.TeacherId == teacherId && s.Date == date && s.Id != ignoreId &&
                            (s.Status == ClassStatus.Pending || s.Status == ClassStatus.Conducted || s.Status == ClassStatus.TeacherAbsent))
                .ToListAsync())
            .FirstOrDefault(s => Overlaps(start, end, s.StartTime, s.EndTime));
        return clash is null ? null
            : $"This overlaps another class for the same teacher on {date:d MMM} ({Range(clash.StartTime, clash.EndTime)}{(clash.Label is null ? "" : ", " + clash.Label)}).";
    }

    private async Task<string?> ScheduleConflictAsync(string teacherId, DayOfWeek day, TimeOnly start, TimeOnly end,
        DateOnly from, DateOnly? to, int? ignoreId)
    {
        var clash = (await _db.TeachingSchedules.AsNoTracking()
                .Where(s => s.TeacherId == teacherId && s.DayOfWeek == day && s.Id != ignoreId &&
                            (s.EffectiveTo == null || s.EffectiveTo >= from) && (to == null || s.EffectiveFrom <= to))
                .ToListAsync())
            .FirstOrDefault(s => Overlaps(start, end, s.StartTime, s.EndTime));
        if (clash != null)
            return $"This overlaps the teacher's weekly class on {day}s, {Range(clash.StartTime, clash.EndTime)}{(clash.Label is null ? "" : " (" + clash.Label + ")")}.";

        // One-off and replacement classes already planned on that weekday.
        var horizon = _clock.Today.AddDays(HorizonDays);
        var sessions = await _db.ClassSessions.AsNoTracking()
            .Where(s => s.TeacherId == teacherId && s.ScheduleId == null && s.Date >= from && s.Date <= horizon &&
                        (to == null || s.Date <= to) && s.Status == ClassStatus.Pending)
            .ToListAsync();
        var one = sessions.FirstOrDefault(s => s.Date.DayOfWeek == day && Overlaps(start, end, s.StartTime, s.EndTime));
        return one is null ? null : $"This overlaps a one-off class on {one.Date:d MMM yyyy} ({Range(one.StartTime, one.EndTime)}).";
    }

    private static string? ValidateTimes(TimeOnly start, TimeOnly end) =>
        end <= start ? "The end time must be after the start time." : null;

    // ------------------------------------------------------------------
    // Weekly schedules
    // ------------------------------------------------------------------

    /// <summary>
    /// Checks that a class chosen for a weekly slot belongs to the slot's
    /// teacher. Returns the class name (the default label) or an error.
    /// </summary>
    private async Task<(string? Name, string? Error)> ClassForScheduleAsync(int? studentClassId, string teacherId)
    {
        if (studentClassId is not int id) return (null, null);
        var cls = await _db.StudentClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (cls is null) return (null, "That class no longer exists.");
        if (cls.TeacherId != teacherId) return (null, "That class belongs to another teacher. Choose one of this teacher's classes.");
        return (cls.Name, null);
    }

    public async Task<ServiceResult> AddScheduleAsync(string teacherId, DayOfWeek day, TimeOnly start, TimeOnly end,
        string? label, string? notes, DateOnly from, DateOnly? to, string actorId, int? studentClassId = null)
    {
        if (!await IsTeacherAsync(teacherId)) return ServiceResult.Fail("Choose a teacher.");
        var (className, classError) = await ClassForScheduleAsync(studentClassId, teacherId);
        if (classError is not null) return ServiceResult.Fail(classError);
        if (string.IsNullOrWhiteSpace(label)) label = className;
        if (ValidateTimes(start, end) is string t) return ServiceResult.Fail(t);
        if (to is DateOnly until && until < from) return ServiceResult.Fail("The end date must be on or after the start date.");
        if (await ScheduleConflictAsync(teacherId, day, start, end, from, to, null) is string c) return ServiceResult.Fail(c);

        var schedule = new TeachingSchedule
        {
            TeacherId = teacherId, DayOfWeek = day, StartTime = start, EndTime = end,
            Label = Clean(label, 100), Notes = Clean(notes, 500), StudentClassId = studentClassId,
            EffectiveFrom = from, EffectiveTo = to, CreatedAt = UtcNow, CreatedById = actorId
        };
        _db.TeachingSchedules.Add(schedule);
        await _db.SaveChangesAsync();
        return ServiceResult.Success(schedule.Id);
    }

    /// <summary>
    /// Adds the same weekly time on several days (one weekly class per day, so
    /// each can be changed or deactivated on its own). All or nothing: if one
    /// day can't be added, none are.
    /// </summary>
    public async Task<(ServiceResult Result, List<int> Ids)> AddSchedulesAsync(string teacherId, IEnumerable<DayOfWeek> days,
        TimeOnly start, TimeOnly end, string? label, string? notes, DateOnly from, DateOnly? to, string actorId, int? studentClassId = null)
    {
        var ordered = days.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList(); // Monday first
        if (ordered.Count == 0) return (ServiceResult.Fail("Choose at least one day."), new());
        var ids = new List<int>();
        await using var tx = await _db.Database.BeginTransactionAsync();
        foreach (var day in ordered)
        {
            var r = await AddScheduleAsync(teacherId, day, start, end, label, notes, from, to, actorId, studentClassId);
            if (!r.Ok)
            {
                await tx.RollbackAsync();
                _db.ChangeTracker.Clear();
                return (ServiceResult.Fail(ordered.Count > 1 ? $"{day}: {r.Error}" : r.Error!), new());
            }
            ids.Add(r.Id!.Value);
        }
        await tx.CommitAsync();
        return (ServiceResult.Success(ids[0]), ids);
    }

    /// <summary>
    /// A transaction this method owns, or a no-op scope when the caller already
    /// started one (the caller then commits or rolls back everything together).
    /// </summary>
    private sealed class TxScope(IDbContextTransaction? owned) : IAsyncDisposable
    {
        public Task CommitAsync() => owned?.CommitAsync() ?? Task.CompletedTask;
        public ValueTask DisposeAsync() => owned?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private async Task<TxScope> JoinOrBeginAsync() =>
        new(_db.Database.CurrentTransaction is null ? await _db.Database.BeginTransactionAsync() : null);

    /// <summary>
    /// The same class's running weekly slots on other days: same teacher and
    /// times, and the same linked class (or, without one, the same name).
    /// Used to change every day of a class at once.
    /// </summary>
    public async Task<List<TeachingSchedule>> OtherDaysAsync(TeachingSchedule s)
    {
        if (s.StudentClassId is null && string.IsNullOrWhiteSpace(s.Label)) return new();
        // Running at the same time as this one (overlapping dates).
        return await _db.TeachingSchedules.AsNoTracking()
            .Where(x => x.Id != s.Id && x.DayOfWeek != s.DayOfWeek && x.TeacherId == s.TeacherId &&
                        x.StartTime == s.StartTime && x.EndTime == s.EndTime &&
                        (x.EffectiveTo == null || x.EffectiveTo >= s.EffectiveFrom) &&
                        (s.EffectiveTo == null || x.EffectiveFrom <= s.EffectiveTo) &&
                        !_db.TeachingSchedules.Any(y => y.ReplacesScheduleId == x.Id) &&
                        (s.StudentClassId != null ? x.StudentClassId == s.StudentClassId : x.StudentClassId == null && x.Label == s.Label))
            .OrderBy(x => ((int)x.DayOfWeek + 6) % 7)
            .ToListAsync();
    }

    /// <summary>
    /// Changes a whole weekly class and, with it, the same class on other days
    /// (<paramref name="otherDayIds"/>, from <see cref="OtherDaysAsync"/>).
    /// Each keeps its own day; everything else (dates included) is applied to all.
    /// All or nothing. See <see cref="EditWholeScheduleAsync"/>.
    /// </summary>
    public async Task<ServiceResult> EditSchedulesAsync(int id, IReadOnlyCollection<int> otherDayIds, string teacherId, DayOfWeek day,
        TimeOnly start, TimeOnly end, string? label, string? notes, DateOnly from, DateOnly? to, string actorId, int? studentClassId = null)
    {
        var primary = await _db.TeachingSchedules.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (primary is null) return ServiceResult.Fail("That weekly class no longer exists.");
        var allowed = (await OtherDaysAsync(primary)).Where(x => otherDayIds.Contains(x.Id)).ToList();

        await using var tx = await _db.Database.BeginTransactionAsync();
        var result = await EditWholeScheduleAsync(id, teacherId, day, start, end, label, notes, from, to, actorId, studentClassId);
        if (result.Ok)
        {
            foreach (var other in allowed)
            {
                var r = await EditWholeScheduleAsync(other.Id, teacherId, other.DayOfWeek, start, end, label, notes, from, to, actorId, studentClassId);
                if (!r.Ok) { result = ServiceResult.Fail($"{other.DayOfWeek}: {r.Error}"); break; }
            }
        }
        if (!result.Ok)
        {
            await tx.RollbackAsync();
            _db.ChangeTracker.Clear();
            return result;
        }
        await tx.CommitAsync();
        return result;
    }

    /// <summary>
    /// Changes a weekly class as a whole: its teacher, day, times, class, name,
    /// notes and its own first and last dates (past dates allowed). Lessons that
    /// already have attendance marked keep their date and outcome but get the new
    /// teacher, times and name. If the new dates or day would leave out a marked
    /// lesson, nothing is changed and the lessons are named. Unmarked lessons are
    /// recreated from the new details when they are next shown.
    /// </summary>
    public async Task<ServiceResult> EditWholeScheduleAsync(int id, string teacherId, DayOfWeek day, TimeOnly start, TimeOnly end,
        string? label, string? notes, DateOnly from, DateOnly? to, string actorId, int? studentClassId = null)
    {
        var schedule = await _db.TeachingSchedules.FirstOrDefaultAsync(s => s.Id == id);
        if (schedule is null) return ServiceResult.Fail("That weekly class no longer exists.");
        if (!await IsTeacherAsync(teacherId) && teacherId != schedule.TeacherId) return ServiceResult.Fail("Choose a teacher.");
        var (className, classError) = await ClassForScheduleAsync(studentClassId, teacherId);
        if (classError is not null) return ServiceResult.Fail(classError);
        if (string.IsNullOrWhiteSpace(label)) label = className;
        if (ValidateTimes(start, end) is string t) return ServiceResult.Fail(t);
        if (to is DateOnly until && until < from) return ServiceResult.Fail("The last date must be on or after the first date.");
        if (await ScheduleConflictAsync(teacherId, day, start, end, from, to, schedule.Id) is string c) return ServiceResult.Fail(c);

        await using var tx = await JoinOrBeginAsync();
        var lessons = await _db.ClassSessions
            .Include(x => x.AuditEntries)
            .Include(x => x.RescheduledTo)
            .Where(x => x.ScheduleId == schedule.Id)
            .ToListAsync();
        // Marked by a person (an automatic school-closure cancellation doesn't count).
        static bool Marked(ClassSession x) =>
            x.RescheduledTo != null || (x.ClosureId == null && (x.Status != ClassStatus.Pending || x.AuditEntries.Count > 0));
        bool Fits(ClassSession x) => x.Date >= from && (to is null || x.Date <= to) && x.Date.DayOfWeek == day;

        var outside = lessons.Where(x => Marked(x) && !Fits(x)).OrderBy(x => x.Date).ToList();
        if (outside.Count > 0)
        {
            var dates = string.Join(", ", outside.Take(5).Select(x => x.Date.ToString("ddd d MMM yyyy")));
            if (outside.Count > 5) dates += $" and {outside.Count - 5} more";
            return ServiceResult.Fail(
                $"Attendance is already marked for {(outside.Count == 1 ? "the lesson" : "lessons")} on {dates}, " +
                $"which would fall outside the new {(outside.Any(x => x.Date.DayOfWeek != day) ? "day or dates" : "dates")}. " +
                "Choose dates that include " + (outside.Count == 1 ? "it" : "them") + ", or clear that attendance first.");
        }

        var cleanLabel = Clean(label, 100);
        foreach (var lesson in lessons.Where(Marked))
        {
            lesson.TeacherId = teacherId;
            lesson.StartTime = start;
            lesson.EndTime = end;
            lesson.Label = cleanLabel;
        }
        // Everything else is recreated from the new details when next shown.
        var rest = lessons.Where(x => !Marked(x)).ToList();
        _db.AttendanceAudits.RemoveRange(rest.SelectMany(x => x.AuditEntries));
        _db.ClassSessions.RemoveRange(rest);

        schedule.TeacherId = teacherId; schedule.DayOfWeek = day; schedule.StartTime = start; schedule.EndTime = end;
        schedule.Label = cleanLabel; schedule.Notes = Clean(notes, 500); schedule.StudentClassId = studentClassId;
        schedule.EffectiveFrom = from; schedule.EffectiveTo = to;
        if (to is null || to >= _clock.Today) schedule.EndedAt = null;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ServiceResult.Success(schedule.Id);
    }

    /// <summary>
    /// Changes a weekly class from a given date. Earlier classes keep the old
    /// version, so past attendance is never rewritten. Only future classes
    /// that are still pending and have no history are replaced.
    /// </summary>
    public async Task<ServiceResult> EditScheduleAsync(int id, string teacherId, DayOfWeek day, TimeOnly start, TimeOnly end,
        string? label, string? notes, DateOnly changeFrom, DateOnly? to, string actorId, int? studentClassId = null)
    {
        var old = await _db.TeachingSchedules.FirstOrDefaultAsync(s => s.Id == id);
        if (old is null) return ServiceResult.Fail("That weekly class no longer exists.");
        if (old.EffectiveTo is DateOnly ended && ended < changeFrom) return ServiceResult.Fail("This weekly class has already ended.");
        if (!await IsTeacherAsync(teacherId)) return ServiceResult.Fail("Choose a teacher.");
        var (className, classError) = await ClassForScheduleAsync(studentClassId, teacherId);
        if (classError is not null) return ServiceResult.Fail(classError);
        if (string.IsNullOrWhiteSpace(label)) label = className;
        if (ValidateTimes(start, end) is string t) return ServiceResult.Fail(t);
        if (to is DateOnly until && until < changeFrom) return ServiceResult.Fail("The end date must be on or after the date the change starts.");
        if (changeFrom < old.EffectiveFrom) changeFrom = old.EffectiveFrom;

        var sameSlot = old.TeacherId == teacherId && old.DayOfWeek == day && old.StartTime == start && old.EndTime == end &&
                       old.StudentClassId == studentClassId;
        if (await ScheduleConflictAsync(teacherId, day, start, end, changeFrom, to, old.Id) is string c) return ServiceResult.Fail(c);

        await using var tx = await JoinOrBeginAsync();
        if (changeFrom == old.EffectiveFrom)
        {
            // Not started yet (or changing from its first day): update in place,
            // unless a class of it already has history that must keep its details.
            if (await LastKeptOccurrenceAsync(old.Id, changeFrom) is DateOnly keptDate)
                return ServiceResult.Fail($"The class on {keptDate:d MMM yyyy} already has a recorded outcome or history. Start the change after that date.");
            await RemoveUntouchedOccurrencesAsync(old.Id, changeFrom);
            old.TeacherId = teacherId; old.DayOfWeek = day; old.StartTime = start; old.EndTime = end;
            old.Label = Clean(label, 100); old.Notes = Clean(notes, 500); old.EffectiveTo = to; old.StudentClassId = studentClassId;
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return ServiceResult.Success(old.Id);
        }

        if (sameSlot && old.EffectiveTo == to)
        {
            // Only the label or notes changed: keep one version and relabel classes still to come.
            old.Label = Clean(label, 100);
            old.Notes = Clean(notes, 500);
            await _db.ClassSessions
                .Where(s => s.ScheduleId == old.Id && s.Date >= changeFrom && s.Status == ClassStatus.Pending)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Label, old.Label));
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return ServiceResult.Success(old.Id);
        }

        if (await LastKeptOccurrenceAsync(old.Id, changeFrom) is DateOnly kept)
            return ServiceResult.Fail($"The class on {kept:d MMM yyyy} already has a recorded outcome or history. Start the change after that date.");
        old.EffectiveTo = changeFrom.AddDays(-1);
        await RemoveUntouchedOccurrencesAsync(old.Id, changeFrom);
        var next = new TeachingSchedule
        {
            TeacherId = teacherId, DayOfWeek = day, StartTime = start, EndTime = end,
            Label = Clean(label, 100), Notes = Clean(notes, 500), StudentClassId = studentClassId,
            EffectiveFrom = changeFrom, EffectiveTo = to, ReplacesScheduleId = old.Id,
            CreatedAt = UtcNow, CreatedById = actorId
        };
        _db.TeachingSchedules.Add(next);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ServiceResult.Success(next.Id);
    }

    /// <summary>Ends a weekly class after a date. Recorded classes stay; pending ones after that date are removed.</summary>
    public async Task<ServiceResult> EndScheduleAsync(int id, DateOnly lastDate)
    {
        var s = await _db.TeachingSchedules.FirstOrDefaultAsync(x => x.Id == id);
        if (s is null) return ServiceResult.Fail("That weekly class no longer exists.");
        if (lastDate < s.EffectiveFrom.AddDays(-1)) lastDate = s.EffectiveFrom.AddDays(-1);
        if (s.EffectiveTo is DateOnly current && current <= lastDate) return ServiceResult.Fail("It already ends on or before that date.");
        s.EffectiveTo = lastDate;
        s.EndedAt = UtcNow;
        await RemoveUntouchedOccurrencesAsync(s.Id, lastDate.AddDays(1));
        await _db.SaveChangesAsync();
        return ServiceResult.Success(s.Id);
    }

    /// <summary>What deleting a weekly class removes, for the confirmation and the result message.</summary>
    public record DeleteCounts(int Versions, int Lessons, int Recorded);

    /// <summary>
    /// Every version of the weekly class the given row belongs to: earlier
    /// versions it replaced and later versions that replaced it.
    /// </summary>
    private async Task<List<TeachingSchedule>> VersionChainAsync(int id)
    {
        var all = await _db.TeachingSchedules.Where(x => x.Id == id).ToListAsync();
        while (all.Count > 0)
        {
            var ids = all.Select(x => x.Id).ToList();
            var earlier = all.Where(x => x.ReplacesScheduleId != null).Select(x => x.ReplacesScheduleId!.Value).ToList();
            var more = await _db.TeachingSchedules
                .Where(x => !ids.Contains(x.Id) &&
                            (earlier.Contains(x.Id) || (x.ReplacesScheduleId != null && ids.Contains(x.ReplacesScheduleId.Value))))
                .ToListAsync();
            if (more.Count == 0) break;
            all.AddRange(more);
        }
        return all;
    }

    /// <summary>Class ids generated by the schedules, plus replacement classes they were rescheduled to.</summary>
    private async Task<List<int>> LessonIdsAsync(List<int> scheduleIds)
    {
        var ids = await _db.ClassSessions.Where(x => x.ScheduleId != null && scheduleIds.Contains(x.ScheduleId.Value))
            .Select(x => x.Id).ToListAsync();
        var frontier = ids;
        while (frontier.Count > 0)
        {
            var f = frontier;
            frontier = await _db.ClassSessions.Where(x => x.RescheduledFromId != null && f.Contains(x.RescheduledFromId.Value))
                .Select(x => x.Id).ToListAsync();
            frontier = frontier.Except(ids).ToList();
            ids.AddRange(frontier);
        }
        return ids;
    }

    /// <summary>How many versions, classes and recorded classes deleting the weekly class removes.</summary>
    public async Task<DeleteCounts?> DeleteCountsAsync(int id)
    {
        var chain = await VersionChainAsync(id);
        if (chain.Count == 0) return null;
        var lessons = await LessonIdsAsync(chain.Select(x => x.Id).ToList());
        var recorded = await _db.ClassSessions.CountAsync(x => lessons.Contains(x.Id) && x.Status != ClassStatus.Pending);
        return new DeleteCounts(chain.Count, lessons.Count, recorded);
    }

    /// <summary>
    /// Permanently deletes a weekly class: every version of it, all its
    /// classes (including replacement classes they were moved to), their
    /// recorded outcomes and outcome history. Use EndScheduleAsync to stop a
    /// class and keep its attendance.
    /// </summary>
    public async Task<(ServiceResult Result, DeleteCounts? Counts, TeachingSchedule? Schedule)> DeleteScheduleAsync(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var chain = await VersionChainAsync(id);
        var schedule = chain.FirstOrDefault(x => x.Id == id);
        if (schedule is null) return (ServiceResult.Fail("That weekly class no longer exists."), null, null);
        var scheduleIds = chain.Select(x => x.Id).ToList();
        var lessons = await LessonIdsAsync(scheduleIds);
        var recorded = await _db.ClassSessions.CountAsync(x => lessons.Contains(x.Id) && x.Status != ClassStatus.Pending);

        await _db.AttendanceAudits.Where(a => lessons.Contains(a.ClassSessionId)).ExecuteDeleteAsync();
        await _db.ClassSessions.Where(x => lessons.Contains(x.Id) && x.RescheduledFromId != null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.RescheduledFromId, (int?)null));
        await _db.ClassSessions.Where(x => lessons.Contains(x.Id)).ExecuteDeleteAsync();
        await _db.TeachingSchedules.Where(x => scheduleIds.Contains(x.Id) && x.ReplacesScheduleId != null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ReplacesScheduleId, (int?)null));
        await _db.TeachingSchedules.Where(x => scheduleIds.Contains(x.Id)).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return (ServiceResult.Success(), new DeleteCounts(chain.Count, lessons.Count, recorded), schedule);
    }

    /// <summary>
    /// Starts an ended weekly class again from a date (today or later), as a
    /// new version, so the gap while it was inactive gets no classes.
    /// </summary>
    public async Task<ServiceResult> ReactivateScheduleAsync(int id, DateOnly from, string actorId)
    {
        var old = await _db.TeachingSchedules.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (old is null) return ServiceResult.Fail("That weekly class no longer exists.");
        if (old.EffectiveTo is not DateOnly ended) return ServiceResult.Fail("This weekly class is still active.");
        if (await _db.TeachingSchedules.AnyAsync(x => x.ReplacesScheduleId == id))
            return ServiceResult.Fail("A newer version of this weekly class exists. Reactivate that one instead.");
        if (from < _clock.Today) return ServiceResult.Fail("Reactivate from today or a later date.");
        if (from <= ended) from = ended.AddDays(1);
        if (old.StudentClassId is int classId && !await _db.StudentClasses.AnyAsync(c => c.Id == classId && c.TeacherId == old.TeacherId))
            return ServiceResult.Fail("Its class no longer exists.");
        if (!await IsTeacherAsync(old.TeacherId)) return ServiceResult.Fail("Its teacher's account is no longer active.");
        if (await ScheduleConflictAsync(old.TeacherId, old.DayOfWeek, old.StartTime, old.EndTime, from, null, null) is string c)
            return ServiceResult.Fail(c);
        var next = new TeachingSchedule
        {
            TeacherId = old.TeacherId, DayOfWeek = old.DayOfWeek, StartTime = old.StartTime, EndTime = old.EndTime,
            Label = old.Label, Notes = old.Notes, StudentClassId = old.StudentClassId,
            EffectiveFrom = from, ReplacesScheduleId = old.Id, CreatedAt = UtcNow, CreatedById = actorId
        };
        _db.TeachingSchedules.Add(next);
        await _db.SaveChangesAsync();
        return ServiceResult.Success(next.Id);
    }

    /// <summary>The latest class of the schedule from that date that can't be removed (it has an outcome or history).</summary>
    private async Task<DateOnly?> LastKeptOccurrenceAsync(int scheduleId, DateOnly from) =>
        await _db.ClassSessions
            .Where(s => s.ScheduleId == scheduleId && s.Date >= from &&
                        (s.Status != ClassStatus.Pending || s.ClosureId != null || s.AuditEntries.Any() || s.RescheduledTo != null))
            .MaxAsync(s => (DateOnly?)s.Date);

    private Task<int> RemoveUntouchedOccurrencesAsync(int scheduleId, DateOnly from) =>
        _db.ClassSessions
            .Where(s => s.ScheduleId == scheduleId && s.Date >= from && s.Status == ClassStatus.Pending &&
                        s.ClosureId == null && !s.AuditEntries.Any() && s.RescheduledTo == null)
            .ExecuteDeleteAsync();

    // ------------------------------------------------------------------
    // One-off classes, rescheduling and outcomes
    // ------------------------------------------------------------------

    public async Task<ServiceResult> AddOneOffAsync(string teacherId, DateOnly date, TimeOnly start, TimeOnly end,
        string? label, string? notes, string actorId)
    {
        if (!await IsTeacherAsync(teacherId)) return ServiceResult.Fail("Choose a teacher.");
        if (ValidateTimes(start, end) is string t) return ServiceResult.Fail(t);
        if (date > _clock.Today.AddDays(HorizonDays)) return ServiceResult.Fail($"Add classes up to {HorizonDays} days ahead.");
        if (await SessionConflictAsync(teacherId, date, start, end) is string c) return ServiceResult.Fail(c);
        var closure = await _db.SchoolClosures.AsNoTracking().FirstOrDefaultAsync(x => x.Date == date);
        if (closure != null) return ServiceResult.Fail($"The school is closed on {date:d MMM yyyy} ({closure.Name}).");

        var s = new ClassSession
        {
            TeacherId = teacherId, Date = date, StartTime = start, EndTime = end,
            Label = Clean(label, 100), Notes = Clean(notes, 500),
            Origin = ClassOrigin.OneOff, CreatedAt = UtcNow, CreatedById = actorId
        };
        _db.ClassSessions.Add(s);
        await _db.SaveChangesAsync();
        return ServiceResult.Success(s.Id);
    }

    /// <summary>Removes a one-off class added by mistake. Only possible while it has no recorded outcome.</summary>
    public async Task<ServiceResult> RemoveOneOffAsync(int id)
    {
        var s = await _db.ClassSessions.Include(x => x.AuditEntries).FirstOrDefaultAsync(x => x.Id == id);
        if (s is null || s.Origin != ClassOrigin.OneOff) return ServiceResult.Fail("Only one-off classes can be removed.");
        if (s.Status != ClassStatus.Pending || s.AuditEntries.Count > 0)
            return ServiceResult.Fail("This class already has a recorded outcome. Mark it cancelled instead, so the history is kept.");
        _db.ClassSessions.Remove(s);
        await _db.SaveChangesAsync();
        return ServiceResult.Success();
    }

    public static readonly ClassStatus[] RecordableStatuses =
        { ClassStatus.Conducted, ClassStatus.TeacherAbsent, ClassStatus.TeacherCancelled, ClassStatus.SchoolCancelled, ClassStatus.Pending };

    /// <summary>Records or corrects a class outcome. Corrections need a note. Every change is audited.</summary>
    public async Task<ServiceResult> SetStatusAsync(int id, ClassStatus to, string? note, uint? expectedVersion, string actorId)
    {
        var s = await _db.ClassSessions.FirstOrDefaultAsync(x => x.Id == id);
        if (s is null) return ServiceResult.Fail("That class no longer exists.");
        if (expectedVersion is uint v && v != s.Version)
            return ServiceResult.Fail("Someone else changed this class a moment ago. Check its current status and try again.");
        if (!RecordableStatuses.Contains(to)) return ServiceResult.Fail("Choose a valid outcome.");
        if (s.Status == ClassStatus.Rescheduled) return ServiceResult.Fail("This class was rescheduled. Undo the reschedule to change it.");
        if (s.Status == to) return ServiceResult.Fail($"It's already marked {StatusLabel(to).ToLowerInvariant()}.");
        if (to is ClassStatus.Conducted or ClassStatus.TeacherAbsent && s.Date > _clock.Today)
            return ServiceResult.Fail("A class can't be marked conducted or absent before its date.");
        note = Clean(note, 500);
        if (s.Status != ClassStatus.Pending && note is null)
            return ServiceResult.Fail("Add a note explaining the correction.");

        Change(s, to, note, actorId);
        if (to != ClassStatus.SchoolCancelled) s.ClosureId = null;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult.Fail("Someone else changed this class a moment ago. Check its current status and try again.");
        }
        return ServiceResult.Success(s.Id);
    }

    /// <summary>Moves a pending class to another date or time. The original stays as "Rescheduled" and is linked to its replacement.</summary>
    public async Task<ServiceResult> RescheduleAsync(int id, DateOnly date, TimeOnly start, TimeOnly end, string? note, string actorId)
    {
        var s = await _db.ClassSessions.Include(x => x.RescheduledTo).FirstOrDefaultAsync(x => x.Id == id);
        if (s is null) return ServiceResult.Fail("That class no longer exists.");
        if (s.Status != ClassStatus.Pending) return ServiceResult.Fail("Only pending classes can be rescheduled.");
        if (s.RescheduledTo != null) return ServiceResult.Fail("This class has already been rescheduled.");
        if (ValidateTimes(start, end) is string t) return ServiceResult.Fail(t);
        if (date == s.Date && start == s.StartTime && end == s.EndTime) return ServiceResult.Fail("Choose a different date or time.");
        if (date > _clock.Today.AddDays(HorizonDays)) return ServiceResult.Fail($"Reschedule up to {HorizonDays} days ahead.");
        if (await SessionConflictAsync(s.TeacherId, date, start, end, s.Id) is string c) return ServiceResult.Fail(c);
        var closure = await _db.SchoolClosures.AsNoTracking().FirstOrDefaultAsync(x => x.Date == date);
        if (closure != null) return ServiceResult.Fail($"The school is closed on {date:d MMM yyyy} ({closure.Name}).");

        await using var tx = await _db.Database.BeginTransactionAsync();
        var replacement = new ClassSession
        {
            TeacherId = s.TeacherId, Date = date, StartTime = start, EndTime = end,
            Label = s.Label, Notes = s.Notes, Origin = ClassOrigin.Replacement,
            RescheduledFromId = s.Id, CreatedAt = UtcNow, CreatedById = actorId
        };
        _db.ClassSessions.Add(replacement);
        Change(s, ClassStatus.Rescheduled,
            Clean($"Moved to {date:ddd d MMM yyyy}, {Range(start, end)}" + (string.IsNullOrWhiteSpace(note) ? "" : $". {note.Trim()}"), 500), actorId);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("This class was changed or rescheduled by someone else. Reload and try again.");
        }
        await tx.CommitAsync();
        return ServiceResult.Success(replacement.Id);
    }

    /// <summary>Undoes a reschedule while the replacement class is still pending with no history.</summary>
    public async Task<ServiceResult> UndoRescheduleAsync(int originalId, string actorId)
    {
        var s = await _db.ClassSessions.Include(x => x.RescheduledTo).ThenInclude(r => r!.AuditEntries)
            .FirstOrDefaultAsync(x => x.Id == originalId);
        if (s is null || s.Status != ClassStatus.Rescheduled || s.RescheduledTo is null)
            return ServiceResult.Fail("This class isn't rescheduled.");
        var r = s.RescheduledTo;
        if (r.Status != ClassStatus.Pending || r.AuditEntries.Count > 0)
            return ServiceResult.Fail("The replacement class already has a recorded outcome, so the reschedule can't be undone.");

        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.ClassSessions.Remove(r);
        Change(s, ClassStatus.Pending, $"Reschedule to {r.Date:d MMM yyyy} undone", actorId);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ServiceResult.Success(s.Id);
    }

    // ------------------------------------------------------------------
    // School closures (holidays)
    // ------------------------------------------------------------------

    public async Task<ServiceResult> AddClosureAsync(DateOnly date, string name, string actorId)
    {
        name = Clean(name, 100) ?? "";
        if (name.Length == 0) return ServiceResult.Fail("Give the closure a name, for example \"Teacher training day\".");
        if (date > _clock.Today.AddDays(HorizonDays * 3)) return ServiceResult.Fail("Choose a date within the next year.");
        if (await _db.SchoolClosures.AnyAsync(c => c.Date == date)) return ServiceResult.Fail($"{date:d MMM yyyy} is already marked as a closure.");
        var closure = new SchoolClosure { Date = date, Name = name, CreatedAt = UtcNow, CreatedById = actorId };
        _db.SchoolClosures.Add(closure);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail($"{date:d MMM yyyy} is already marked as a closure.");
        }
        await EnsureOccurrencesAsync(date, date);
        return ServiceResult.Success(closure.Id);
    }

    /// <summary>Removes a closure. Classes it cancelled go back to pending, with the change in their history.</summary>
    public async Task<ServiceResult> RemoveClosureAsync(int id, string actorId)
    {
        var closure = await _db.SchoolClosures.FirstOrDefaultAsync(c => c.Id == id);
        if (closure is null) return ServiceResult.Fail("That closure no longer exists.");
        await using var tx = await _db.Database.BeginTransactionAsync();
        var sessions = await _db.ClassSessions.Where(s => s.ClosureId == id).ToListAsync();
        foreach (var s in sessions)
        {
            if (s.Status == ClassStatus.SchoolCancelled) Change(s, ClassStatus.Pending, $"Closure removed: {closure.Name}", actorId);
            s.ClosureId = null;
        }
        _db.SchoolClosures.Remove(closure);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return ServiceResult.Success();
    }

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return value.Length > max ? value[..max] : value;
    }
}
