using System.Net;
using Evalora.Models;
using Evalora.Models.Teaching;
using Evalora.Services;
using Evalora.Services.Teaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Evalora.Tests;

/// <summary>Teachers' classes in the admin teaching timetable (synthetic data only).</summary>
public class ClassTimetableTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassTimetableTests(EvaloraFactory factory) => _factory = factory;

    private const string ClassesUrl = "/Teacher/Classes";

    private DateOnly Today()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<SchoolClock>().Today;
    }

    private async Task<(ApplicationUser Teacher, HttpClient Client)> TeacherAsync()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Timetable Teacher", Roles.Teacher);
        return (teacher, await TestStaff.SignInAsync(_factory, teacher.UserName!));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string handler, Dictionary<string, string> fields, string query = "") =>
        TestStaff.PostFormAsync(client, ClassesUrl, fields, $"{ClassesUrl}?handler={handler}{query}");

    private static Dictionary<string, string> Lesson(DayOfWeek day, string start, string end, DateOnly? from = null)
    {
        var f = new Dictionary<string, string> { ["Days"] = day.ToString(), ["Start"] = start, ["End"] = end };
        if (from is DateOnly d) f["From"] = d.ToString("yyyy-MM-dd");
        return f;
    }

    private async Task<List<TeachingSchedule>> SchedulesOfAsync(string teacherId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TeachingSchedules.AsNoTracking().Where(s => s.TeacherId == teacherId).ToListAsync();
    }

    /// <summary>A weekly slot of the class that started two weeks ago, with one recorded lesson.</summary>
    private async Task<(TeachingSchedule Schedule, ClassSession Recorded)> StartedScheduleAsync(string teacherId, int classId, string label)
    {
        var today = Today();
        var from = today.AddDays(-14);
        await using var db = _factory.CreateDbContext();
        var schedule = new TeachingSchedule
        {
            TeacherId = teacherId, DayOfWeek = from.DayOfWeek, StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 0),
            Label = label, StudentClassId = classId, EffectiveFrom = from, CreatedAt = DateTime.UtcNow, CreatedById = teacherId
        };
        db.TeachingSchedules.Add(schedule);
        await db.SaveChangesAsync();
        var recorded = new ClassSession
        {
            TeacherId = teacherId, Date = from, StartTime = schedule.StartTime, EndTime = schedule.EndTime, Label = label,
            ScheduleId = schedule.Id, Status = ClassStatus.Conducted, CreatedAt = DateTime.UtcNow
        };
        var upcoming = new ClassSession
        {
            TeacherId = teacherId, Date = from.AddDays(21), StartTime = schedule.StartTime, EndTime = schedule.EndTime, Label = label,
            ScheduleId = schedule.Id, Status = ClassStatus.Pending, CreatedAt = DateTime.UtcNow
        };
        db.ClassSessions.AddRange(recorded, upcoming);
        await db.SaveChangesAsync();
        return (schedule, recorded);
    }

    [Fact]
    public async Task Creating_a_class_with_a_weekly_lesson_adds_it_to_the_timetable()
    {
        var (teacher, client) = await TeacherAsync();
        var fields = Lesson(DayOfWeek.Wednesday, "10:00", "11:00");
        fields["Name"] = "M.3/1";
        fields["Code"] = "M.3/1";
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Create", fields)).StatusCode);

        await using var db = _factory.CreateDbContext();
        var cls = await db.StudentClasses.SingleAsync(c => c.TeacherId == teacher.Id);
        var schedule = Assert.Single(await SchedulesOfAsync(teacher.Id));
        Assert.Equal(cls.Id, schedule.StudentClassId);
        Assert.Equal("M.3/1", schedule.Label);
        Assert.Equal(DayOfWeek.Wednesday, schedule.DayOfWeek);
        Assert.Equal(new TimeOnly(10, 0), schedule.StartTime);
        Assert.Equal(Today(), schedule.EffectiveFrom);
        Assert.Equal(teacher.Id, schedule.CreatedById);
        Assert.True(await db.AdminActivities.AnyAsync(a => a.ActorId == teacher.Id && a.Action == "class.timetable-added"));
    }

    [Fact]
    public async Task The_lessons_appear_in_attendance_without_admin_entry()
    {
        var (teacher, client) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Attendance class");
        var day = Today().AddDays(2).DayOfWeek;
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "AddTime", Lesson(day, "13:00", "14:00"), $"&id={cls.Id}")).StatusCode);

        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ClassSessionService>().EnsureOccurrencesAsync(Today(), Today().AddDays(13));
        await using var db = _factory.CreateDbContext();
        var sessions = await db.ClassSessions.Where(s => s.TeacherId == teacher.Id).ToListAsync();
        Assert.Equal(2, sessions.Count);
        Assert.All(sessions, s =>
        {
            Assert.Equal("Attendance class", s.Label);
            Assert.Equal(ClassStatus.Pending, s.Status);
            Assert.Equal(day, s.Date.DayOfWeek);
        });

        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var schedulePage = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Teaching/Schedule?teacher={teacher.Id}"));
        Assert.Contains("Attendance class", schedulePage);
        Assert.Contains("Added by teacher", schedulePage);
    }

    [Fact]
    public async Task Incomplete_or_too_old_lessons_are_refused_and_nothing_is_created()
    {
        var (teacher, client) = await TeacherAsync();
        var partial = new Dictionary<string, string> { ["Name"] = "Half", ["Code"] = "HALF-1", ["Days"] = "Monday" };
        var r1 = await PostAsync(client, "Create", partial);
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Contains("Enter the start and end time", await ClassSeed.PageTextAsync(r1));

        var past = Lesson(DayOfWeek.Monday, "09:00", "10:00", Today().AddDays(-StudentClassService.MaxBackdateDays - 1));
        past["Name"] = "Past";
        past["Code"] = "PAST-1";
        var r2 = await PostAsync(client, "Create", past);
        Assert.Contains("at most a year ago", await ClassSeed.PageTextAsync(r2));

        var backwards = Lesson(DayOfWeek.Monday, "10:00", "09:00");
        backwards["Name"] = "Backwards";
        backwards["Code"] = "BACK-1";
        Assert.Contains("must end after it starts", await ClassSeed.PageTextAsync(await PostAsync(client, "Create", backwards)));

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.StudentClasses.AnyAsync(c => c.TeacherId == teacher.Id));
        Assert.Empty(await SchedulesOfAsync(teacher.Id));
    }

    [Fact]
    public async Task Overlapping_lessons_for_the_same_teacher_are_refused()
    {
        var (teacher, client) = await TeacherAsync();
        var a = await ClassSeed.AddClassAsync(_factory, teacher.Id, "A");
        var b = await ClassSeed.AddClassAsync(_factory, teacher.Id, "B");
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "AddTime", Lesson(DayOfWeek.Friday, "09:00", "10:00"), $"&id={a.Id}")).StatusCode);
        var clash = await PostAsync(client, "AddTime", Lesson(DayOfWeek.Friday, "09:30", "10:30"), $"&id={b.Id}");
        Assert.Equal(HttpStatusCode.OK, clash.StatusCode);
        Assert.Contains("overlaps", await ClassSeed.PageTextAsync(clash));
        Assert.Single(await SchedulesOfAsync(teacher.Id));
    }

    [Fact]
    public async Task Teacher_can_remove_a_lesson_only_before_it_starts()
    {
        var (teacher, client) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Removable");
        var future = Today().AddDays(3);
        await PostAsync(client, "AddTime", Lesson(future.DayOfWeek, "15:00", "16:00", future), $"&id={cls.Id}");
        var upcoming = Assert.Single(await SchedulesOfAsync(teacher.Id));
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ClassSessionService>().EnsureOccurrencesAsync(Today(), Today().AddDays(20));

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "RemoveTime", new(), $"&id={cls.Id}&scheduleId={upcoming.Id}")).StatusCode);
        Assert.Empty(await SchedulesOfAsync(teacher.Id));
        await using (var db = _factory.CreateDbContext())
        {
            Assert.False(await db.ClassSessions.AnyAsync(s => s.TeacherId == teacher.Id));
            Assert.True(await db.AdminActivities.AnyAsync(a => a.ActorId == teacher.Id && a.Action == "class.timetable-removed"));
        }

        var (started, recorded) = await StartedScheduleAsync(teacher.Id, cls.Id, "Removable");
        var refused = await PostAsync(client, "RemoveTime", new(), $"&id={cls.Id}&scheduleId={started.Id}");
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        await using var check = _factory.CreateDbContext();
        Assert.True(await check.TeachingSchedules.AnyAsync(s => s.Id == started.Id));
        Assert.Equal(ClassStatus.Conducted, (await check.ClassSessions.SingleAsync(s => s.Id == recorded.Id)).Status);
    }

    [Fact]
    public async Task Another_teacher_cannot_add_or_remove_lessons_of_a_class()
    {
        var (owner, ownerClient) = await TeacherAsync();
        var (_, intruder) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, owner.Id, "Owned");
        var future = Today().AddDays(4);
        await PostAsync(ownerClient, "AddTime", Lesson(future.DayOfWeek, "08:00", "09:00", future), $"&id={cls.Id}");
        var schedule = Assert.Single(await SchedulesOfAsync(owner.Id));

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(intruder, "AddTime", Lesson(DayOfWeek.Monday, "12:00", "13:00"), $"&id={cls.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(intruder, "RemoveTime", new(), $"&id={cls.Id}&scheduleId={schedule.Id}")).StatusCode);
        Assert.Single(await SchedulesOfAsync(owner.Id));
    }

    [Fact]
    public async Task Renaming_a_class_relabels_running_lessons_but_not_recorded_ones()
    {
        var (teacher, client) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Old label");
        var (schedule, recorded) = await StartedScheduleAsync(teacher.Id, cls.Id, "Old label");

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Update", new() { ["Name"] = "New label", ["Code"] = cls.Code }, $"&id={cls.Id}")).StatusCode);

        await using var db = _factory.CreateDbContext();
        Assert.Equal("New label", (await db.TeachingSchedules.SingleAsync(s => s.Id == schedule.Id)).Label);
        Assert.Equal("Old label", (await db.ClassSessions.SingleAsync(s => s.Id == recorded.Id)).Label);
        Assert.Equal("New label", (await db.ClassSessions.SingleAsync(s => s.ScheduleId == schedule.Id && s.Status == ClassStatus.Pending)).Label);
    }

    [Fact]
    public async Task Admin_links_a_weekly_class_to_a_teachers_class_but_not_to_another_teachers()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Linked Teacher", Roles.Teacher);
        var other = await TestStaff.CreateAsync(_factory, "Other Teacher", Roles.Teacher);
        var mine = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Admin linked");
        var theirs = await ClassSeed.AddClassAsync(_factory, other.Id, "Not theirs");
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        const string url = "/Admin/Teaching/WeeklyClass";
        Dictionary<string, string> Form(int classId) => new()
        {
            ["Input.TeacherId"] = teacher.Id, ["Input.Days"] = "Tuesday", ["Input.Start"] = "11:00", ["Input.End"] = "12:00",
            ["Input.From"] = Today().ToString("yyyy-MM-dd"), ["Input.StudentClassId"] = classId.ToString(), ["Input.Label"] = ""
        };

        var wrong = await TestStaff.PostFormAsync(admin, url, Form(theirs.Id));
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("belongs to another teacher", await ClassSeed.PageTextAsync(wrong));
        Assert.Empty(await SchedulesOfAsync(teacher.Id));

        Assert.Equal(HttpStatusCode.Redirect, (await TestStaff.PostFormAsync(admin, url, Form(mine.Id))).StatusCode);
        var schedule = Assert.Single(await SchedulesOfAsync(teacher.Id));
        Assert.Equal(mine.Id, schedule.StudentClassId);
        Assert.Equal("Admin linked", schedule.Label);

        // The teacher sees the admin's slot on the class card.
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var page = await client.GetStringAsync(ClassesUrl);
        Assert.Contains("Tuesdays", page);
    }

    [Fact]
    public async Task A_back_dated_lesson_entered_by_mistake_can_be_removed_until_attendance_is_recorded()
    {
        var (teacher, client) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Typo lesson");
        var from = Today().AddDays(-14);
        await PostAsync(client, "AddTime", Lesson(from.DayOfWeek, "07:00", "08:00", from), $"&id={cls.Id}");
        var slot = Assert.Single(await SchedulesOfAsync(teacher.Id));
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ClassSessionService>().EnsureOccurrencesAsync(from, Today());

        Assert.Contains("Remove<span class=\"sr-only\">", await client.GetStringAsync(ClassesUrl));
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "RemoveTime", new(), $"&id={cls.Id}&scheduleId={slot.Id}")).StatusCode);
        Assert.Empty(await SchedulesOfAsync(teacher.Id));
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.ClassSessions.AnyAsync(s => s.ScheduleId == slot.Id));
    }

    private static FormUrlEncodedContent Form(IEnumerable<KeyValuePair<string, string>> pairs) => new(pairs);

    /// <summary>Posts a form that repeats a field (several ticked days).</summary>
    private static async Task<HttpResponseMessage> PostPairsAsync(HttpClient client, string pageUrl, string postUrl, List<KeyValuePair<string, string>> pairs)
    {
        var page = await client.GetStringAsync(pageUrl);
        var token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        pairs.Add(new("__RequestVerificationToken", token));
        return await client.PostAsync(postUrl, Form(pairs));
    }

    [Fact]
    public async Task A_class_can_meet_on_several_days_each_a_separate_weekly_slot()
    {
        var (teacher, client) = await TeacherAsync();
        var from = Today().AddDays(1);
        var pairs = new List<KeyValuePair<string, string>>
        {
            new("Name", "Weekend class"), new("Code", EvaloraFactory.TestCode()),
            new("Days", "Saturday"), new("Days", "Sunday"), new("Start", "09:00"), new("End", "10:30"), new("From", from.ToString("yyyy-MM-dd"))
        };
        var response = await PostPairsAsync(client, ClassesUrl, $"{ClassesUrl}?handler=Create", pairs);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var slots = await SchedulesOfAsync(teacher.Id);
        Assert.Equal(new[] { DayOfWeek.Saturday, DayOfWeek.Sunday }, slots.Select(s => s.DayOfWeek).OrderBy(d => ((int)d + 6) % 7));
        Assert.All(slots, s => { Assert.Equal(new TimeOnly(9, 0), s.StartTime); Assert.Equal("Weekend class", s.Label); Assert.NotNull(s.StudentClassId); });

        // Adding Wednesday and Saturday again at an overlapping time adds neither.
        var classId = slots[0].StudentClassId!.Value;
        var clash = new List<KeyValuePair<string, string>>
        {
            new("Days", "Wednesday"), new("Days", "Saturday"), new("Start", "10:00"), new("End", "11:00"), new("From", from.ToString("yyyy-MM-dd"))
        };
        var refused = await PostPairsAsync(client, ClassesUrl, $"{ClassesUrl}?handler=AddTime&id={classId}", clash);
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Saturday", await ClassSeed.PageTextAsync(refused));
        Assert.Equal(2, (await SchedulesOfAsync(teacher.Id)).Count);
    }

    [Fact]
    public async Task Admin_adds_a_weekly_class_on_several_days()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Multi Day Teacher", Roles.Teacher);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        const string url = "/Admin/Teaching/WeeklyClass";
        List<KeyValuePair<string, string>> Pairs(params string[] days)
        {
            var p = new List<KeyValuePair<string, string>>
            {
                new("Input.TeacherId", teacher.Id), new("Input.Start", "13:00"), new("Input.End", "14:00"),
                new("Input.From", Today().ToString("yyyy-MM-dd")), new("Input.Label", "Three a week")
            };
            p.AddRange(days.Select(d => new KeyValuePair<string, string>("Input.Days", d)));
            return p;
        }

        var none = await PostPairsAsync(admin, url, url, Pairs());
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        Assert.Contains("Choose at least one day", await ClassSeed.PageTextAsync(none));

        Assert.Equal(HttpStatusCode.Redirect, (await PostPairsAsync(admin, url, url, Pairs("Monday", "Wednesday", "Friday"))).StatusCode);
        var slots = await SchedulesOfAsync(teacher.Id);
        Assert.Equal(3, slots.Count);
        Assert.Equal(new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday }.OrderBy(d => d), slots.Select(s => s.DayOfWeek).OrderBy(d => d));

        // Editing one slot keeps the single-day form and leaves the others alone.
        var edit = await admin.GetStringAsync($"{url}?id={slots[0].Id}");
        Assert.Contains("name=\"Input.Day\"", edit);
        Assert.DoesNotContain("name=\"Input.Days\"", edit);
    }

    [Fact]
    public void Day_lists_read_naturally_monday_first()
    {
        Assert.Equal("Saturdays and Sundays", StudentClassService.DayList(new[] { DayOfWeek.Sunday, DayOfWeek.Saturday }));
        Assert.Equal("Mondays, Wednesdays and Fridays", StudentClassService.DayList(new[] { DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Wednesday }));
        Assert.Equal("Tuesdays", StudentClassService.DayList(new[] { DayOfWeek.Tuesday, DayOfWeek.Tuesday }));
    }

    [Fact]
    public async Task Admin_changes_every_day_of_a_class_at_once_and_all_or_nothing()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "All Days Teacher", Roles.Teacher);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var from = Today().AddDays(1);
        int other;
        using (var scope = _factory.Services.CreateScope())
        {
            var sessions = scope.ServiceProvider.GetRequiredService<ClassSessionService>();
            var (added, _) = await sessions.AddSchedulesAsync(teacher.Id, new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday },
                new TimeOnly(13, 0), new TimeOnly(14, 0), "Algebra 2", null, from, null, teacher.Id);
            Assert.True(added.Ok);
            // A different class of the same teacher at the same time: never offered or changed.
            other = (await sessions.AddScheduleAsync(teacher.Id, DayOfWeek.Tuesday, new TimeOnly(13, 0), new TimeOnly(14, 0), "Other class", null, from, null, teacher.Id)).Id!.Value;
        }
        var slots = await SchedulesOfAsync(teacher.Id);
        var mon = slots.Single(s => s.DayOfWeek == DayOfWeek.Monday);
        var wed = slots.Single(s => s.DayOfWeek == DayOfWeek.Wednesday);
        var fri = slots.Single(s => s.DayOfWeek == DayOfWeek.Friday);
        const string url = "/Admin/Teaching/WeeklyClass";

        var page = await admin.GetStringAsync($"{url}?id={mon.Id}");
        Assert.Contains("Also change", page);
        Assert.Contains($"value=\"{wed.Id}\"", page);
        Assert.Contains($"value=\"{fri.Id}\"", page);
        Assert.DoesNotContain($"name=\"AlsoChange\" value=\"{other}\"", page);

        List<KeyValuePair<string, string>> Edit(string start, string end, params int[] also)
        {
            var p = new List<KeyValuePair<string, string>>
            {
                new("Input.TeacherId", teacher.Id), new("Input.Day", "Monday"), new("Input.Start", start), new("Input.End", end),
                new("Input.Label", "Algebra 2"), new("Input.From", from.ToString("yyyy-MM-dd"))
            };
            p.AddRange(also.Select(a => new KeyValuePair<string, string>("AlsoChange", a.ToString())));
            return p;
        }

        // Monday and Wednesday move to 15:00 (the other class's id is ignored); Friday is left alone.
        var ok = await PostPairsAsync(admin, $"{url}?id={mon.Id}", $"{url}?id={mon.Id}", Edit("15:00", "16:00", wed.Id, other));
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var after = await SchedulesOfAsync(teacher.Id);
        Assert.Equal(new TimeOnly(15, 0), after.Single(s => s.Id == mon.Id).StartTime);
        Assert.Equal(new TimeOnly(15, 0), after.Single(s => s.Id == wed.Id).StartTime);
        Assert.Equal(DayOfWeek.Wednesday, after.Single(s => s.Id == wed.Id).DayOfWeek);
        Assert.Equal(new TimeOnly(13, 0), after.Single(s => s.Id == fri.Id).StartTime);
        Assert.Equal(new TimeOnly(13, 0), after.Single(s => s.Id == other).StartTime);

        // A clash on one of the days refuses the whole change: Wednesday 17:00 is taken.
        using (var scope = _factory.Services.CreateScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<ClassSessionService>()
                .AddScheduleAsync(teacher.Id, DayOfWeek.Wednesday, new TimeOnly(17, 0), new TimeOnly(18, 0), "Blocker", null, from, null, teacher.Id)).Ok);
        var refused = await PostPairsAsync(admin, $"{url}?id={mon.Id}", $"{url}?id={mon.Id}", Edit("17:00", "18:00", wed.Id));
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Wednesday", await ClassSeed.PageTextAsync(refused));
        var unchanged = await SchedulesOfAsync(teacher.Id);
        Assert.Equal(new TimeOnly(15, 0), unchanged.Single(s => s.Id == mon.Id).StartTime);
        Assert.Equal(new TimeOnly(15, 0), unchanged.Single(s => s.Id == wed.Id).StartTime);
    }

    [Fact]
    public async Task A_class_already_running_can_start_in_the_past_and_its_lessons_show_in_attendance()
    {
        var (teacher, client) = await TeacherAsync();
        var from = Today().AddDays(-28);
        var fields = Lesson(from.DayOfWeek, "09:00", "10:30", from);
        fields["Name"] = "Running already";
        fields["Code"] = EvaloraFactory.TestCode();
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Create", fields)).StatusCode);

        var slot = Assert.Single(await SchedulesOfAsync(teacher.Id));
        Assert.Equal(from, slot.EffectiveFrom);
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ClassSessionService>().EnsureOccurrencesAsync(from, Today());
        await using var db = _factory.CreateDbContext();
        Assert.True(await db.ClassSessions.CountAsync(s => s.ScheduleId == slot.Id && s.Date < Today()) >= 4);
    }
}
