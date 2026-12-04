using System.Net;
using System.Text;
using Evalora.Models;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.TestStaff;

namespace Evalora.Tests;

// Teaching schedules, class occurrences, attendance, audit and reports.
public class TeachingTests : IClassFixture<EvaloraFactory>
{
    private static readonly TimeOnly Nine = new(9, 0), Ten = new(10, 0), Eleven = new(11, 0);
    private readonly EvaloraFactory _factory;

    public TeachingTests(EvaloraFactory factory) => _factory = factory;

    private sealed class Ctx : IDisposable
    {
        private readonly IServiceScope _scope;
        public Ctx(IServiceProvider services) { _scope = services.CreateScope(); }
        public ClassSessionService Sessions => _scope.ServiceProvider.GetRequiredService<ClassSessionService>();
        public AttendanceReportService Reports => _scope.ServiceProvider.GetRequiredService<AttendanceReportService>();
        public DateOnly Today => _scope.ServiceProvider.GetRequiredService<SchoolClock>().Today;
        public void Dispose() => _scope.Dispose();
    }

    private Ctx NewCtx() => new(_factory.Services);

    private async Task<(ApplicationUser Teacher, ApplicationUser Admin)> PeopleAsync() =>
        (await CreateAsync(_factory, "Teacher " + Guid.NewGuid().ToString("N")[..4], Roles.Teacher),
         await CreateAsync(_factory, "Admin " + Guid.NewGuid().ToString("N")[..4], Roles.Admin));

    private async Task<List<ClassSession>> ClassesAsync(string teacherId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.ClassSessions.AsNoTracking().Where(s => s.TeacherId == teacherId).OrderBy(s => s.Date).ThenBy(s => s.StartTime).ToListAsync();
    }

    private async Task<ClassSession> OccurrenceAsync(string teacherId, DateOnly date)
    {
        using (var c = NewCtx()) await c.Sessions.EnsureOccurrencesAsync(date, date);
        return (await ClassesAsync(teacherId)).Single(s => s.Date == date && s.Status != ClassStatus.Rescheduled && s.Origin == ClassOrigin.Recurring);
    }

    [Fact]
    public async Task Weekly_schedule_generates_each_class_once()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        var start = c.Today.AddDays(-27);
        var added = await c.Sessions.AddScheduleAsync(teacher.Id, start.DayOfWeek, Nine, Ten, "Maths", null, start, null, admin.Id);
        Assert.True(added.Ok, added.Error);

        await c.Sessions.EnsureOccurrencesAsync(start, c.Today);
        await c.Sessions.EnsureOccurrencesAsync(start, c.Today);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var parallel = NewCtx();
            await parallel.Sessions.EnsureOccurrencesAsync(start, parallel.Today);
        }));

        var classes = await ClassesAsync(teacher.Id);
        Assert.Equal(4, classes.Count); // start, +7, +14, +21 (start + 27 days is today, a different weekday)
        Assert.All(classes, s => Assert.Equal(start.DayOfWeek, s.Date.DayOfWeek));
        Assert.Equal(classes.Count, classes.Select(s => s.Date).Distinct().Count());
        Assert.All(classes, s => Assert.Equal(ClassStatus.Pending, s.Status));
    }

    [Fact]
    public async Task Overlapping_and_invalid_classes_are_rejected()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        var day = c.Today;
        Assert.True((await c.Sessions.AddScheduleAsync(teacher.Id, day.DayOfWeek, Nine, Ten, null, null, day, null, admin.Id)).Ok);
        Assert.False((await c.Sessions.AddScheduleAsync(teacher.Id, day.DayOfWeek, new(9, 30), Eleven, null, null, day, null, admin.Id)).Ok);
        Assert.False((await c.Sessions.AddScheduleAsync(teacher.Id, day.DayOfWeek, Ten, Nine, null, null, day, null, admin.Id)).Ok);
        Assert.False((await c.Sessions.AddOneOffAsync(teacher.Id, day, new(9, 45), Eleven, null, null, admin.Id)).Ok);
        Assert.True((await c.Sessions.AddOneOffAsync(teacher.Id, day, Ten, Eleven, null, null, admin.Id)).Ok); // touching is fine
        // Only teachers can be scheduled.
        Assert.False((await c.Sessions.AddScheduleAsync(admin.Id, day.DayOfWeek, Nine, Ten, null, null, day, null, admin.Id)).Ok);
        // Another teacher at the same time is fine.
        var (other, _) = await PeopleAsync();
        Assert.True((await c.Sessions.AddScheduleAsync(other.Id, day.DayOfWeek, Nine, Ten, null, null, day, null, admin.Id)).Ok);
    }

    [Fact]
    public async Task Every_status_change_is_audited_and_corrections_need_a_note()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        var day = c.Today.AddDays(-1);
        await c.Sessions.AddScheduleAsync(teacher.Id, day.DayOfWeek, Nine, Ten, null, null, day, null, admin.Id);
        var s = await OccurrenceAsync(teacher.Id, day);

        Assert.True((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.Conducted, null, s.Version, admin.Id)).Ok);
        var noNote = await c.Sessions.SetStatusAsync(s.Id, ClassStatus.TeacherAbsent, "  ", null, admin.Id);
        Assert.False(noNote.Ok);
        Assert.Contains("note", noNote.Error);
        Assert.False((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.TeacherAbsent, "stale", s.Version, admin.Id)).Ok); // stale version
        Assert.True((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.TeacherAbsent, "Marked by mistake", null, admin.Id)).Ok);
        Assert.False((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.Rescheduled, "x", null, admin.Id)).Ok); // only via reschedule

        await using var db = _factory.CreateDbContext();
        var audit = await db.AttendanceAudits.Where(a => a.ClassSessionId == s.Id).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, audit.Count);
        Assert.Equal((ClassStatus.Pending, ClassStatus.Conducted), (audit[0].FromStatus, audit[0].ToStatus));
        Assert.Equal((ClassStatus.Conducted, ClassStatus.TeacherAbsent), (audit[1].FromStatus, audit[1].ToStatus));
        Assert.Equal("Marked by mistake", audit[1].Note);
        Assert.All(audit, a => Assert.Equal(admin.Id, a.ChangedById));
        var current = await db.ClassSessions.SingleAsync(x => x.Id == s.Id);
        Assert.Equal(ClassStatus.TeacherAbsent, current.Status);
        Assert.Equal(admin.Id, current.StatusChangedById);
    }

    [Fact]
    public async Task Future_classes_cannot_be_marked_conducted_or_absent()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        var day = c.Today.AddDays(3);
        await c.Sessions.AddOneOffAsync(teacher.Id, day, Nine, Ten, null, null, admin.Id);
        var s = (await ClassesAsync(teacher.Id)).Single();
        Assert.False((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.Conducted, null, null, admin.Id)).Ok);
        Assert.False((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.TeacherAbsent, null, null, admin.Id)).Ok);
        Assert.True((await c.Sessions.SetStatusAsync(s.Id, ClassStatus.TeacherCancelled, "Planned leave", null, admin.Id)).Ok);
    }

    [Fact]
    public async Task Rescheduled_classes_are_linked_counted_once_and_can_be_undone()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        var day = c.Today.AddDays(-2);
        await c.Sessions.AddScheduleAsync(teacher.Id, day.DayOfWeek, Nine, Ten, "Science", null, day, day, admin.Id);
        var original = await OccurrenceAsync(teacher.Id, day);

        var moved = await c.Sessions.RescheduleAsync(original.Id, day.AddDays(1), Eleven, new(12, 0), "Trip", admin.Id);
        Assert.True(moved.Ok, moved.Error);
        Assert.False((await c.Sessions.RescheduleAsync(original.Id, day.AddDays(1), new(13, 0), new(14, 0), null, admin.Id)).Ok);

        var classes = await ClassesAsync(teacher.Id);
        var o = classes.Single(x => x.Id == original.Id);
        var r = classes.Single(x => x.Id == moved.Id);
        Assert.Equal(ClassStatus.Rescheduled, o.Status);
        Assert.Equal(original.Id, r.RescheduledFromId);
        Assert.Equal(ClassOrigin.Replacement, r.Origin);
        Assert.Equal("Science", r.Label);

        Assert.True((await c.Sessions.SetStatusAsync(r.Id, ClassStatus.Conducted, null, null, admin.Id)).Ok);
        var report = await c.Reports.PeriodAsync(day, day.AddDays(1), teacher.Id);
        var t = report.Rows.Single().Totals;
        Assert.Equal(1, t.Classes);       // the original is not counted again
        Assert.Equal(1, t.Conducted);
        Assert.Equal(1, t.Rescheduled);
        Assert.Equal(1.0, t.Completion);

        // Undo only while the replacement has no outcome.
        Assert.False((await c.Sessions.UndoRescheduleAsync(original.Id, admin.Id)).Ok);
        Assert.True((await c.Sessions.SetStatusAsync(r.Id, ClassStatus.Pending, "Recorded too early", null, admin.Id)).Ok);
        Assert.False((await c.Sessions.UndoRescheduleAsync(original.Id, admin.Id)).Ok); // it has history now

        // A fresh reschedule can be undone cleanly.
        var day2 = c.Today.AddDays(-3);
        await c.Sessions.AddOneOffAsync(teacher.Id, day2, Nine, Ten, null, null, admin.Id);
        var oneOff = (await ClassesAsync(teacher.Id)).Single(x => x.Date == day2);
        var m2 = await c.Sessions.RescheduleAsync(oneOff.Id, c.Today.AddDays(2), Nine, Ten, null, admin.Id);
        Assert.True(m2.Ok, m2.Error);
        Assert.True((await c.Sessions.UndoRescheduleAsync(oneOff.Id, admin.Id)).Ok);
        var after = await ClassesAsync(teacher.Id);
        Assert.DoesNotContain(after, x => x.Id == m2.Id);
        Assert.Equal(ClassStatus.Pending, after.Single(x => x.Id == oneOff.Id).Status);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(2, await db.AttendanceAudits.CountAsync(a => a.ClassSessionId == oneOff.Id)); // moved, then undone
    }

    [Fact]
    public async Task School_closures_cancel_pending_classes_and_can_be_reverted()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        // A date far enough back that no other test uses it.
        var day = c.Today.AddDays(-60 - Random.Shared.Next(0, 200));
        await c.Sessions.AddScheduleAsync(teacher.Id, day.DayOfWeek, Nine, Ten, null, null, day, day, admin.Id);
        await c.Sessions.AddOneOffAsync(teacher.Id, day, Eleven, new(12, 0), null, null, admin.Id);
        var recurring = await OccurrenceAsync(teacher.Id, day);
        Assert.True((await c.Sessions.SetStatusAsync(recurring.Id, ClassStatus.Conducted, null, null, admin.Id)).Ok);

        var closure = await c.Sessions.AddClosureAsync(day, "Flood day", admin.Id);
        Assert.True(closure.Ok, closure.Error);
        var classes = await ClassesAsync(teacher.Id);
        Assert.Equal(ClassStatus.Conducted, classes.Single(x => x.Id == recurring.Id).Status); // recorded classes untouched
        var oneOff = classes.Single(x => x.Origin == ClassOrigin.OneOff);
        Assert.Equal(ClassStatus.SchoolCancelled, oneOff.Status);
        Assert.Equal(closure.Id, oneOff.ClosureId);

        var t = (await c.Reports.PeriodAsync(day, day, teacher.Id)).Rows.Single().Totals;
        Assert.Equal(2, t.Classes);
        Assert.Equal(1, t.Obligations);
        Assert.Equal(0, t.Missed);       // school cancellations never count against the teacher
        Assert.Equal(1, t.SchoolCancelled);

        Assert.False((await c.Sessions.AddOneOffAsync(teacher.Id, day, new(14, 0), new(15, 0), null, null, admin.Id)).Ok);
        Assert.True((await c.Sessions.RemoveClosureAsync(closure.Id!.Value, admin.Id)).Ok);
        var reverted = (await ClassesAsync(teacher.Id)).Single(x => x.Id == oneOff.Id);
        Assert.Equal(ClassStatus.Pending, reverted.Status);
        Assert.Null(reverted.ClosureId);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(2, await db.AttendanceAudits.CountAsync(a => a.ClassSessionId == oneOff.Id));
    }

    [Fact]
    public async Task Editing_a_schedule_keeps_past_classes_and_refuses_to_rewrite_recorded_ones()
    {
        var (teacher, admin) = await PeopleAsync();
        using var c = NewCtx();
        var first = c.Today.AddDays(-14);
        var created = await c.Sessions.AddScheduleAsync(teacher.Id, first.DayOfWeek, Nine, Ten, "Art", null, first, null, admin.Id);
        await c.Sessions.EnsureOccurrencesAsync(first, c.Today.AddDays(21));
        var past = await OccurrenceAsync(teacher.Id, first);
        Assert.True((await c.Sessions.SetStatusAsync(past.Id, ClassStatus.Conducted, null, null, admin.Id)).Ok);

        // From the recorded date: refused.
        var refused = await c.Sessions.EditScheduleAsync(created.Id!.Value, teacher.Id, first.DayOfWeek, Ten, Eleven, "Art", null, first, null, admin.Id);
        Assert.False(refused.Ok);

        var from = first.AddDays(7);
        var edited = await c.Sessions.EditScheduleAsync(created.Id!.Value, teacher.Id, first.DayOfWeek, Ten, Eleven, "Art 2", null, from, null, admin.Id);
        Assert.True(edited.Ok, edited.Error);
        Assert.NotEqual(created.Id, edited.Id);
        await c.Sessions.EnsureOccurrencesAsync(first, c.Today.AddDays(21));

        var classes = await ClassesAsync(teacher.Id);
        var kept = classes.Single(x => x.Id == past.Id);
        Assert.Equal(Nine, kept.StartTime);
        Assert.Equal(ClassStatus.Conducted, kept.Status);
        Assert.All(classes.Where(x => x.Date >= from), x => Assert.Equal(Ten, x.StartTime));
        Assert.Equal(classes.Count, classes.Select(x => x.Date).Distinct().Count());

        await using var db = _factory.CreateDbContext();
        var versions = await db.TeachingSchedules.Where(s => s.TeacherId == teacher.Id).OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal(from.AddDays(-1), versions[0].EffectiveTo);
        Assert.Equal(versions[0].Id, versions[1].ReplacesScheduleId);

        // Ending the schedule removes only untouched future classes.
        Assert.True((await c.Sessions.EndScheduleAsync(edited.Id!.Value, c.Today)).Ok);
        Assert.DoesNotContain(await ClassesAsync(teacher.Id), x => x.Date > c.Today);
        Assert.Contains(await ClassesAsync(teacher.Id), x => x.Id == past.Id);
    }

    [Fact]
    public async Task Daily_overview_and_reports_use_the_documented_formulas()
    {
        var (teacher, admin) = await PeopleAsync();
        var (idle, _) = await PeopleAsync();
        using var c = NewCtx();
        var day = c.Today.AddDays(-1);
        var outcomes = new[] { ClassStatus.Conducted, ClassStatus.Conducted, ClassStatus.TeacherAbsent, ClassStatus.TeacherCancelled, ClassStatus.SchoolCancelled, ClassStatus.Pending };
        for (var i = 0; i < outcomes.Length; i++)
        {
            var r = await c.Sessions.AddOneOffAsync(teacher.Id, day, new(8 + i, 0), new(8 + i, 50), $"Class {i}", null, admin.Id);
            Assert.True(r.Ok, r.Error);
            if (outcomes[i] != ClassStatus.Pending)
                Assert.True((await c.Sessions.SetStatusAsync(r.Id!.Value, outcomes[i], "n", null, admin.Id)).Ok);
        }

        var overview = await c.Reports.DailyAsync(day);
        var mine = overview.Teachers.Single(t => t.Teacher.Id == teacher.Id).Totals;
        Assert.Equal(6, mine.Classes);
        Assert.Equal(5, mine.Obligations);   // 6 − 1 school cancelled
        Assert.Equal(2, mine.Conducted);
        Assert.Equal(2, mine.Missed);        // absent + teacher cancelled
        Assert.Equal(1, mine.Pending);
        Assert.Equal(0.5, mine.Completion);  // 2 ÷ (2 + 2)

        var none = overview.Teachers.Single(t => t.Teacher.Id == idle.Id);
        Assert.False(none.HasClasses);
        Assert.Equal(0, none.Totals.Missed);
        Assert.Null(none.Totals.Completion);

        var daily = await c.Reports.PeriodAsync(day, day);
        Assert.Equal(overview.Totals, daily.Totals); // the daily report and the overview agree
        var monthly = await c.Reports.PeriodAsync(new DateOnly(day.Year, day.Month, 1), new DateOnly(day.Year, day.Month, 1).AddMonths(1).AddDays(-1), teacher.Id);
        Assert.Equal(mine, monthly.Rows.Single().Totals);
    }

    [Fact]
    public void Csv_cells_are_escaped_against_formula_injection()
    {
        Assert.Equal("\"'=HYPERLINK(\"\"x\"\")\"", AttendanceReportService.Cell("=HYPERLINK(\"x\")"));
        Assert.Equal("'+1", AttendanceReportService.Cell("+1"));
        Assert.Equal("'-1", AttendanceReportService.Cell("-1"));
        Assert.Equal("'@SUM(A1)", AttendanceReportService.Cell("@SUM(A1)"));
        Assert.Equal("\"a, b\"", AttendanceReportService.Cell("a, b"));
        Assert.Equal("-1", AttendanceReportService.Cell(-1)); // numbers are not text
        Assert.Equal("", AttendanceReportService.Cell(null));
        var bytes = AttendanceReportService.ToCsv(new[] { new object?[] { "a", 1 } });
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal("a,1\r\n", Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public async Task Only_admins_can_use_teaching_management()
    {
        var (teacher, admin) = await PeopleAsync();
        var teacherClient = await SignInAsync(_factory, teacher.UserName!);
        var adminClient = await SignInAsync(_factory, admin.UserName!);
        var paths = new[]
        {
            "/Admin/Teaching/Schedule", "/Admin/Teaching/WeeklyClass", "/Admin/Teaching/OneOffClass",
            "/Admin/Teaching/Attendance", "/Admin/Teaching/Reports", "/Admin/Teaching/Reports?view=daily",
        };
        foreach (var path in paths)
        {
            Assert.True(IsAccessDenied(await teacherClient.GetAsync(path)), $"teacher reached {path}");
            var ok = await adminClient.GetAsync(path);
            Assert.True(ok.StatusCode == HttpStatusCode.OK, $"{path} returned {(int)ok.StatusCode}");
        }
        Assert.True(IsAccessDenied(await teacherClient.GetAsync("/Admin/Teaching/Reports?handler=Export&kind=classes")));

        var csv = await adminClient.GetAsync("/Admin/Teaching/Reports?handler=Export&kind=summary");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("evalora-attendance-", csv.Content.Headers.ContentDisposition!.FileNameStar ?? csv.Content.Headers.ContentDisposition.FileName!.Trim('"'));

        // Teachers can't post attendance changes either.
        using var c = NewCtx();
        await c.Sessions.AddOneOffAsync(teacher.Id, c.Today, Nine, Ten, null, null, admin.Id);
        var cls = (await ClassesAsync(teacher.Id)).Single();
        var token = StudentFlow.ExtractToken(await teacherClient.GetStringAsync("/Teacher"));
        var post = await teacherClient.PostAsync($"/Admin/Teaching/Attendance?handler=Status&id={cls.Id}",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["status"] = "Conducted", ["__RequestVerificationToken"] = token }));
        Assert.True(IsAccessDenied(post));
        Assert.Equal(ClassStatus.Pending, (await ClassesAsync(teacher.Id)).Single().Status);

        // Admin posts work through the page.
        var recorded = await PostFormAsync(adminClient, "/Admin/Teaching/Attendance", new() { ["status"] = "Conducted" },
            $"/Admin/Teaching/Attendance?handler=Status&id={cls.Id}");
        Assert.Equal(HttpStatusCode.Redirect, recorded.StatusCode);
        Assert.Equal(ClassStatus.Conducted, (await ClassesAsync(teacher.Id)).Single().Status);
    }
}
