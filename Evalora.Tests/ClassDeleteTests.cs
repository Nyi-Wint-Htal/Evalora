using System.Net;
using Evalora.Models;
using Evalora.Models.Teaching;
using Evalora.Services;
using Evalora.Services.Teaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Evalora.Tests;

/// <summary>Deleting and deactivating weekly classes (admin) and teachers' classes (synthetic data only).</summary>
public class ClassDeleteTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassDeleteTests(EvaloraFactory factory) => _factory = factory;

    private const string ScheduleUrl = "/Admin/Teaching/Schedule";
    private const string ClassesUrl = "/Teacher/Classes";

    private DateOnly Today()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<SchoolClock>().Today;
    }

    private static TeachingSchedule Slot(string teacherId, DateOnly from, int hour, int? classId = null, int? replaces = null, DateOnly? to = null) => new()
    {
        TeacherId = teacherId, DayOfWeek = from.DayOfWeek, StartTime = new TimeOnly(hour, 0), EndTime = new TimeOnly(hour + 1, 0),
        Label = "Delete test", StudentClassId = classId, EffectiveFrom = from, EffectiveTo = to, ReplacesScheduleId = replaces,
        CreatedAt = DateTime.UtcNow, CreatedById = teacherId
    };

    private static ClassSession Lesson(TeachingSchedule s, DateOnly date, ClassStatus status = ClassStatus.Pending) => new()
    {
        TeacherId = s.TeacherId, Date = date, StartTime = s.StartTime, EndTime = s.EndTime, Label = s.Label,
        ScheduleId = s.Id, Origin = ClassOrigin.Recurring, Status = status, CreatedAt = DateTime.UtcNow
    };

    private static Task<HttpResponseMessage> AdminPostAsync(HttpClient admin, string handler, int id, Dictionary<string, string>? fields = null) =>
        TestStaff.PostFormAsync(admin, ScheduleUrl, fields ?? new(), $"{ScheduleUrl}?handler={handler}&id={id}");

    private static Task<HttpResponseMessage> TeacherPostAsync(HttpClient client, string handler, int id) =>
        TestStaff.PostFormAsync(client, ClassesUrl, new(), $"{ClassesUrl}?handler={handler}&id={id}");

    /// <summary>
    /// A weekly class edited once (two versions), with a recorded lesson and its
    /// audit entry, a pending lesson, and a lesson rescheduled to a replacement.
    /// </summary>
    private async Task<(TeachingSchedule First, TeachingSchedule Current, ClassSession Replacement)> HistoryAsync(string teacherId, int hour)
    {
        var today = Today();
        await using var db = _factory.CreateDbContext();
        var first = Slot(teacherId, today.AddDays(-21), hour, to: today.AddDays(-8));
        db.TeachingSchedules.Add(first);
        await db.SaveChangesAsync();
        var current = Slot(teacherId, today.AddDays(-7), hour, replaces: first.Id);
        db.TeachingSchedules.Add(current);
        await db.SaveChangesAsync();

        var recorded = Lesson(first, first.EffectiveFrom, ClassStatus.Conducted);
        var moved = Lesson(current, current.EffectiveFrom, ClassStatus.Rescheduled);
        var pending = Lesson(current, current.EffectiveFrom.AddDays(14));
        db.ClassSessions.AddRange(recorded, moved, pending);
        await db.SaveChangesAsync();
        var replacement = new ClassSession
        {
            TeacherId = teacherId, Date = current.EffectiveFrom.AddDays(1), StartTime = current.StartTime, EndTime = current.EndTime,
            Origin = ClassOrigin.Replacement, RescheduledFromId = moved.Id, Status = ClassStatus.Conducted, CreatedAt = DateTime.UtcNow
        };
        db.ClassSessions.Add(replacement);
        db.AttendanceAudits.Add(new AttendanceAudit
        {
            ClassSessionId = recorded.Id, FromStatus = ClassStatus.Pending, ToStatus = ClassStatus.Conducted,
            ChangedById = teacherId, ChangedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return (first, current, replacement);
    }

    [Fact]
    public async Task Admin_deletes_a_weekly_class_with_all_its_versions_lessons_and_history()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Delete Teacher", Roles.Teacher);
        var other = await TestStaff.CreateAsync(_factory, "Untouched Teacher", Roles.Teacher);
        var (first, current, replacement) = await HistoryAsync(teacher.Id, 9);
        var (keep, _, _) = await HistoryAsync(other.Id, 9);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        var page = await admin.GetStringAsync($"{ScheduleUrl}?teacher={teacher.Id}");
        Assert.Contains("every version of it), all 4 of its classes, including 3 with recorded attendance", System.Net.WebUtility.HtmlDecode(page));

        Assert.Equal(HttpStatusCode.Redirect, (await AdminPostAsync(admin, "Delete", current.Id)).StatusCode);

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.TeachingSchedules.AnyAsync(s => s.TeacherId == teacher.Id));
        Assert.False(await db.ClassSessions.AnyAsync(s => s.TeacherId == teacher.Id));
        Assert.False(await db.ClassSessions.AnyAsync(s => s.Id == replacement.Id));
        Assert.False(await db.AttendanceAudits.AnyAsync(a => a.ChangedById == teacher.Id));
        Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "schedule.deleted" && a.TargetId == current.Id.ToString()));
        // Another teacher's weekly class is untouched.
        Assert.Equal(2, await db.TeachingSchedules.CountAsync(s => s.TeacherId == other.Id));
        Assert.Equal(4, await db.ClassSessions.CountAsync(s => s.TeacherId == other.Id));
        Assert.True(await db.TeachingSchedules.AnyAsync(s => s.Id == keep.Id));
    }

    [Fact]
    public async Task Deleting_an_earlier_version_removes_the_whole_weekly_class()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Version Teacher", Roles.Teacher);
        var (first, _, _) = await HistoryAsync(teacher.Id, 11);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        Assert.Equal(HttpStatusCode.Redirect, (await AdminPostAsync(admin, "Delete", first.Id)).StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.TeachingSchedules.AnyAsync(s => s.TeacherId == teacher.Id));
    }

    [Fact]
    public async Task Admin_deactivates_keeping_attendance_and_reactivates_from_a_later_date()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Deactivate Teacher", Roles.Teacher);
        var (_, current, replacement) = await HistoryAsync(teacher.Id, 13);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var today = Today();

        var last = today.AddDays(-1);
        var end = await AdminPostAsync(admin, "End", current.Id, new() { ["lastDate"] = last.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.Redirect, end.StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            var ended = await db.TeachingSchedules.SingleAsync(s => s.Id == current.Id);
            Assert.Equal(last, ended.EffectiveTo);
            Assert.False(await db.ClassSessions.AnyAsync(s => s.ScheduleId == current.Id && s.Date > last && s.Status == ClassStatus.Pending));
            Assert.True(await db.ClassSessions.AnyAsync(s => s.Id == replacement.Id));
            Assert.Equal(1, await db.AttendanceAudits.CountAsync(a => a.ChangedById == teacher.Id));
        }

        var past = await admin.GetStringAsync($"{ScheduleUrl}?teacher={teacher.Id}&past=true");
        Assert.Contains("Reactivate", past);

        // Can't restart in the past.
        await AdminPostAsync(admin, "Reactivate", current.Id, new() { ["fromDate"] = today.AddDays(-3).ToString("yyyy-MM-dd") });
        await using (var db = _factory.CreateDbContext())
            Assert.False(await db.TeachingSchedules.AnyAsync(s => s.ReplacesScheduleId == current.Id));

        var from = today.AddDays(7);
        Assert.Equal(HttpStatusCode.Redirect, (await AdminPostAsync(admin, "Reactivate", current.Id, new() { ["fromDate"] = from.ToString("yyyy-MM-dd") })).StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            var next = await db.TeachingSchedules.SingleAsync(s => s.ReplacesScheduleId == current.Id);
            Assert.Equal(from, next.EffectiveFrom);
            Assert.Null(next.EffectiveTo);
            Assert.Equal(current.StartTime, next.StartTime);
            Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "schedule.reactivated"));
        }
        // Only the newest version can be reactivated.
        await AdminPostAsync(admin, "Reactivate", current.Id, new() { ["fromDate"] = from.AddDays(7).ToString("yyyy-MM-dd") });
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(1, await db.TeachingSchedules.CountAsync(s => s.ReplacesScheduleId == current.Id));
    }

    [Fact]
    public async Task Teachers_cannot_use_the_admin_delete()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "No Admin Teacher", Roles.Teacher);
        var (_, current, _) = await HistoryAsync(teacher.Id, 15);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        // A valid antiforgery token from the teacher's own page, posted to the admin handler.
        var response = await TestStaff.PostFormAsync(client, ClassesUrl, new(), $"{ScheduleUrl}?handler=Delete&id={current.Id}");
        Assert.True(TestStaff.IsAccessDenied(response), $"Expected access denied, got {(int)response.StatusCode}");
        await using var db = _factory.CreateDbContext();
        Assert.True(await db.TeachingSchedules.AnyAsync(s => s.Id == current.Id));
    }

    [Fact]
    public async Task Teacher_deletes_an_unused_class_removing_unstarted_lessons_and_keeping_started_ones()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Class Delete Teacher", Roles.Teacher);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "To delete");
        var today = Today();
        TeachingSchedule started, upcoming;
        await using (var db = _factory.CreateDbContext())
        {
            started = Slot(teacher.Id, today.AddDays(-14), 9, cls.Id);
            upcoming = Slot(teacher.Id, today.AddDays(3), 14, cls.Id);
            db.TeachingSchedules.AddRange(started, upcoming);
            await db.SaveChangesAsync();
            db.ClassSessions.AddRange(Lesson(started, started.EffectiveFrom, ClassStatus.Conducted), Lesson(started, today.AddDays(7)),
                Lesson(upcoming, upcoming.EffectiveFrom));
            await db.SaveChangesAsync();
        }

        Assert.Contains("Delete<span class=\"sr-only\"> To delete", await client.GetStringAsync(ClassesUrl));
        Assert.Equal(HttpStatusCode.Redirect, (await TeacherPostAsync(client, "Delete", cls.Id)).StatusCode);

        await using var check = _factory.CreateDbContext();
        Assert.False(await check.StudentClasses.AnyAsync(c => c.Id == cls.Id));
        Assert.False(await check.TeachingSchedules.AnyAsync(s => s.Id == upcoming.Id));
        var kept = await check.TeachingSchedules.SingleAsync(s => s.Id == started.Id);
        Assert.Null(kept.StudentClassId);
        Assert.Equal(today, kept.EffectiveTo);
        Assert.True(await check.ClassSessions.AnyAsync(s => s.ScheduleId == started.Id && s.Status == ClassStatus.Conducted));
        Assert.False(await check.ClassSessions.AnyAsync(s => s.ScheduleId == started.Id && s.Date > today));
        Assert.True(await check.AdminActivities.AnyAsync(a => a.ActorId == teacher.Id && a.Action == "class.deleted"));
    }

    [Fact]
    public async Task A_class_students_have_used_cannot_be_deleted()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await TestStaff.CreateAsync(_factory, "Used Class Teacher", Roles.Teacher);
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);
        await using (var db = _factory.CreateDbContext())
        {
            var user = teacher;
            var name = await db.StudentClasses.Where(c => c.Id == link.ClassId).Select(c => c.Name).SingleAsync();
            var client = await TestStaff.SignInAsync(_factory, user.UserName!);
            Assert.DoesNotContain($"Delete<span class=\"sr-only\"> {System.Net.WebUtility.HtmlEncode(name)}", await client.GetStringAsync(ClassesUrl));
            Assert.Equal(HttpStatusCode.Redirect, (await TeacherPostAsync(client, "Delete", link.ClassId)).StatusCode);
        }
        await using var check = _factory.CreateDbContext();
        Assert.True(await check.StudentClasses.AnyAsync(c => c.Id == link.ClassId));
        Assert.True(await check.TestAttempts.AnyAsync(a => a.StudentClassId == link.ClassId));
    }

    [Fact]
    public async Task Another_teacher_cannot_delete_or_deactivate_a_class()
    {
        var owner = await TestStaff.CreateAsync(_factory, "Owner Teacher", Roles.Teacher);
        var intruder = await TestStaff.CreateAsync(_factory, "Intruder Teacher", Roles.Teacher);
        var cls = await ClassSeed.AddClassAsync(_factory, owner.Id, "Protected");
        var client = await TestStaff.SignInAsync(_factory, intruder.UserName!);
        Assert.Equal(HttpStatusCode.NotFound, (await TeacherPostAsync(client, "Delete", cls.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TeacherPostAsync(client, "Deactivate", cls.Id)).StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.True((await db.StudentClasses.SingleAsync(c => c.Id == cls.Id)).IsActive);
    }

    [Fact]
    public async Task Deactivating_a_class_ends_its_weekly_lessons_after_today_and_keeps_recorded_ones()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Deactivate Class Teacher", Roles.Teacher);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Ending");
        var today = Today();
        TeachingSchedule started;
        await using (var db = _factory.CreateDbContext())
        {
            started = Slot(teacher.Id, today.AddDays(-14), 10, cls.Id);
            db.TeachingSchedules.Add(started);
            await db.SaveChangesAsync();
            db.ClassSessions.AddRange(Lesson(started, started.EffectiveFrom, ClassStatus.Conducted), Lesson(started, today.AddDays(7)));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Redirect, (await TeacherPostAsync(client, "Deactivate", cls.Id)).StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            Assert.False((await db.StudentClasses.SingleAsync(c => c.Id == cls.Id)).IsActive);
            var s = await db.TeachingSchedules.SingleAsync(x => x.Id == started.Id);
            Assert.Equal(today, s.EffectiveTo);
            Assert.Equal(cls.Id, s.StudentClassId);
            Assert.Equal(1, await db.ClassSessions.CountAsync(x => x.ScheduleId == started.Id));
            Assert.True(await db.AdminActivities.AnyAsync(a => a.ActorId == teacher.Id && a.Action == "class.deactivated"));
        }

        Assert.Equal(HttpStatusCode.Redirect, (await TeacherPostAsync(client, "Activate", cls.Id)).StatusCode);
        await using var check = _factory.CreateDbContext();
        Assert.True((await check.StudentClasses.SingleAsync(c => c.Id == cls.Id)).IsActive);
    }
}
