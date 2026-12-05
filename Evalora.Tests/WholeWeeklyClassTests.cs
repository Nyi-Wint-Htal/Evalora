using System.Net;
using Evalora.Models;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.TestStaff;

namespace Evalora.Tests;

/// <summary>Admins change a weekly class as a whole, including past dates.</summary>
public class WholeWeeklyClassTests : IClassFixture<EvaloraFactory>
{
    private static readonly TimeOnly Nine = new(9, 0), Ten = new(10, 0), Eleven = new(11, 0);
    private readonly EvaloraFactory _factory;

    public WholeWeeklyClassTests(EvaloraFactory factory) => _factory = factory;

    private async Task<List<ClassSession>> LessonsAsync(int scheduleId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.ClassSessions.AsNoTracking().Where(s => s.ScheduleId == scheduleId).OrderBy(s => s.Date).ToListAsync();
    }

    [Fact]
    public async Task The_whole_class_changes_marked_lessons_get_the_new_details_and_keep_their_outcome()
    {
        var teacher = await CreateAsync(_factory, "Whole Teacher " + Guid.NewGuid().ToString("N")[..4], Roles.Teacher);
        var other = await CreateAsync(_factory, "Other Teacher " + Guid.NewGuid().ToString("N")[..4], Roles.Teacher);
        var admin = await CreateAsync(_factory, "Whole Admin " + Guid.NewGuid().ToString("N")[..4], Roles.Admin);
        using var scope = _factory.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<ClassSessionService>();
        var today = scope.ServiceProvider.GetRequiredService<SchoolClock>().Today;

        var first = today.AddDays(-21);
        var last = today.AddDays(14);
        var id = (await sessions.AddScheduleAsync(teacher.Id, first.DayOfWeek, Nine, Ten, "PC055", null, first, last, admin.Id)).Id!.Value;
        await sessions.EnsureOccurrencesAsync(first, last);
        var lessons = await LessonsAsync(id);
        Assert.Equal(6, lessons.Count);
        var taught = lessons[1];
        Assert.True((await sessions.SetStatusAsync(taught.Id, ClassStatus.Conducted, null, null, admin.Id)).Ok);

        // Moving the first date after the taught lesson is refused and names it.
        var refused = await sessions.EditSchedulesAsync(id, [], teacher.Id, first.DayOfWeek, Nine, Ten, "PC055", null, taught.Date.AddDays(1), last, admin.Id);
        Assert.False(refused.Ok);
        Assert.Contains(taught.Date.ToString("d MMM yyyy"), refused.Error);
        // So is moving it to another weekday.
        var otherDay = (DayOfWeek)(((int)first.DayOfWeek + 1) % 7);
        Assert.False((await sessions.EditSchedulesAsync(id, [], teacher.Id, otherDay, Nine, Ten, "PC055", null, first, last, admin.Id)).Ok);

        // A past first date, a new teacher, time and name, ending a week earlier.
        var newFirst = first.AddDays(-7);
        var newLast = last.AddDays(-7);
        var edited = await sessions.EditSchedulesAsync(id, [], other.Id, first.DayOfWeek, Ten, Eleven, "PC055 Foundation", "Room 2", newFirst, newLast, admin.Id);
        Assert.True(edited.Ok, edited.Error);
        Assert.Equal(id, edited.Id); // same class, no new version

        await sessions.EnsureOccurrencesAsync(newFirst, last);
        lessons = await LessonsAsync(id);
        Assert.Equal(6, lessons.Count);
        Assert.Equal(newFirst, lessons[0].Date);
        Assert.Equal(newLast, lessons[^1].Date);
        Assert.All(lessons, l =>
        {
            Assert.Equal(other.Id, l.TeacherId);
            Assert.Equal(Ten, l.StartTime);
            Assert.Equal("PC055 Foundation", l.Label);
        });
        var kept = lessons.Single(l => l.Id == taught.Id);
        Assert.Equal(ClassStatus.Conducted, kept.Status);

        await using var db = _factory.CreateDbContext();
        var schedule = await db.TeachingSchedules.SingleAsync(s => s.Id == id);
        Assert.Equal((newFirst, newLast), (schedule.EffectiveFrom, schedule.EffectiveTo));
        Assert.False(await db.TeachingSchedules.AnyAsync(s => s.ReplacesScheduleId == id));
    }

    [Fact]
    public async Task The_edit_page_shows_the_class_dates_and_accepts_a_past_first_date()
    {
        var teacher = await CreateAsync(_factory, "Page Teacher " + Guid.NewGuid().ToString("N")[..4], Roles.Teacher);
        int id; DateOnly first;
        using (var scope = _factory.Services.CreateScope())
        {
            var sessions = scope.ServiceProvider.GetRequiredService<ClassSessionService>();
            var today = scope.ServiceProvider.GetRequiredService<SchoolClock>().Today;
            first = today.AddDays(-7);
            id = (await sessions.AddScheduleAsync(teacher.Id, first.DayOfWeek, Nine, Ten, "PC056", null, first, first.AddDays(7), teacher.Id)).Id!.Value;
        }
        var admin = await SignInSuperAdminAsync(_factory);
        var page = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Teaching/WeeklyClass?id={id}"));
        Assert.Contains($"value=\"{first:yyyy-MM-dd}\"", page);
        Assert.DoesNotContain("Change starts on", page);

        var earlier = first.AddDays(-14);
        var response = await PostFormAsync(admin, $"/Admin/Teaching/WeeklyClass?id={id}", new()
        {
            ["Input.TeacherId"] = teacher.Id,
            ["Input.Day"] = first.DayOfWeek.ToString(),
            ["Input.Start"] = "09:00",
            ["Input.End"] = "10:00",
            ["Input.Label"] = "PC056",
            ["Input.From"] = earlier.ToString("yyyy-MM-dd"),
            ["Input.To"] = first.AddDays(7).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(earlier, (await db.TeachingSchedules.SingleAsync(s => s.Id == id)).EffectiveFrom);
    }
}
