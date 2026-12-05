using System.Net;
using System.Text.Json;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Published assessments: new versions, unpublish, archive and restore, duplicate, delete.</summary>
public class AssessmentLifecycleTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public AssessmentLifecycleTests(EvaloraFactory factory) => _factory = factory;

    private async Task<int> TestIdAsync(SeededAssessment link)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TeacherAssessments.Where(t => t.Id == link.TeacherAssessmentId).Select(t => t.TestId).SingleAsync();
    }

    private static Task<HttpResponseMessage> SaveConfigurationAsync(HttpClient admin, int testId, int count, string marks, string? minutes) =>
        TestStaff.PostFormAsync(admin, $"/Admin/Tests/Configure/{testId}", new()
        {
            ["Input[0].QuestionType"] = "MultipleChoice",
            ["Input[0].QuestionCount"] = count.ToString(),
            ["Input[0].MarksPerQuestion"] = marks,
            ["TimeLimitMinutes"] = minutes ?? ""
        }, $"/Admin/Tests/Configure/{testId}?handler=Save");

    private static Task<HttpResponseMessage> ActAsync(HttpClient admin, int testId, string handler) =>
        TestStaff.PostFormAsync(admin, $"/Admin/Tests/Review?id={testId}", new(), $"/Admin/Tests/Review?id={testId}&handler={handler}");

    [Fact]
    public async Task A_published_assessment_can_be_changed_and_started_attempts_keep_their_version()
    {
        var link = await _factory.SeedAssessmentAsync(timeLimitMinutes: 30);
        var testId = await TestIdAsync(link);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        // Not used yet: version 1 is updated in place.
        var saved = await SaveConfigurationAsync(admin, testId, 2, "2", "30");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            Assert.Equal(1, await db.TestVersions.CountAsync(v => v.TestId == testId));
            Assert.Equal(2m, (await db.TestFormatRules.SingleAsync(r => r.TestId == testId)).MarksPerQuestion);
        }

        // A student starts on version 1.
        var student = _factory.CreateStudentClient();
        var first = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        Assert.Equal(2, first.QuestionIds.Count);

        // Now the change becomes version 2.
        saved = await SaveConfigurationAsync(admin, testId, 1, "5", "45");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var review = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Tests/Review?id={testId}"));
        Assert.Contains("Saved as version 2", review);

        var second = await StartAsync(_factory.CreateStudentClient(), link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        Assert.Single(second.QuestionIds);

        await using (var db = _factory.CreateDbContext())
        {
            var a1 = await db.TestAttempts.Include(a => a.TestVersion).Include(a => a.Questions).SingleAsync(a => a.AttemptPublicId == first.AttemptPublicId);
            var a2 = await db.TestAttempts.Include(a => a.TestVersion).Include(a => a.Questions).SingleAsync(a => a.AttemptPublicId == second.AttemptPublicId);
            Assert.Equal(1, a1.TestVersion.VersionNumber);
            Assert.Equal(2, a2.TestVersion.VersionNumber);
            Assert.All(a1.Questions, q => Assert.Equal(2m, q.Marks));
            Assert.Equal(5m, a2.Questions.Single().Marks);
            Assert.True(a2.DeadlineAt > a1.DeadlineAt!.Value.AddMinutes(10)); // 45 vs 30 minutes
        }

        // The first student can still finish on version 1.
        var fields = new Dictionary<string, string> { ["__RequestVerificationToken"] = first.Token, ["AutoSubmit"] = "false" };
        foreach (var id in first.QuestionIds) fields[$"Answers[{id}]"] = JsonSerializer.Serialize("4");
        Assert.Equal(HttpStatusCode.Redirect, (await student.PostAsync(first.TakeUrl + "?handler=Submit", new FormUrlEncodedContent(fields))).StatusCode);
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(4m, (await db.TestAttempts.SingleAsync(a => a.AttemptPublicId == first.AttemptPublicId)).Score);
    }

    [Fact]
    public async Task Unpublishing_stops_new_starts_but_students_already_taking_it_can_finish()
    {
        var link = await _factory.SeedAssessmentAsync();
        var testId = await TestIdAsync(link);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var student = _factory.CreateStudentClient();
        var started = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");

        Assert.Equal(HttpStatusCode.Redirect, (await ActAsync(admin, testId, "Unpublish")).StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            Assert.False((await db.Tests.SingleAsync(t => t.Id == testId)).IsPublished);
            Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "assessment.unpublished" && a.TargetId == testId.ToString()));
        }

        var start = WebUtility.HtmlDecode(await _factory.CreateStudentClient().GetStringAsync($"/Assessments/Start/{link.PublicId}"));
        Assert.Contains("isn't available right now", start);

        Assert.Equal(HttpStatusCode.OK, (await student.GetAsync(started.TakeUrl)).StatusCode);
        var fields = new Dictionary<string, string> { ["__RequestVerificationToken"] = started.Token, ["AutoSubmit"] = "false" };
        foreach (var id in started.QuestionIds) fields[$"Answers[{id}]"] = JsonSerializer.Serialize("4");
        var submitted = await student.PostAsync(started.TakeUrl + "?handler=Submit", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await student.GetAsync(submitted.Headers.Location!.OriginalString)).StatusCode);

        // Publishing again works.
        Assert.Equal(HttpStatusCode.Redirect, (await ActAsync(admin, testId, "Publish")).StatusCode);
        await using (var db = _factory.CreateDbContext())
            Assert.True((await db.Tests.SingleAsync(t => t.Id == testId)).IsPublished);
    }

    [Fact]
    public async Task Archiving_hides_it_and_restoring_brings_it_back_as_a_draft()
    {
        var link = await _factory.SeedAssessmentAsync();
        var testId = await TestIdAsync(link);
        string title;
        await using (var db = _factory.CreateDbContext()) title = (await db.Tests.SingleAsync(t => t.Id == testId)).Title;
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        await ActAsync(admin, testId, "Archive");
        var list = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Tests"));
        Assert.DoesNotContain(title, list);
        var archived = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Tests?archived=true"));
        Assert.Contains(title, archived);
        var start = WebUtility.HtmlDecode(await _factory.CreateStudentClient().GetStringAsync($"/Assessments/Start/{link.PublicId}"));
        Assert.Contains("isn't available right now", start);

        // Can't be published while archived.
        await ActAsync(admin, testId, "Publish");
        await using (var db = _factory.CreateDbContext())
            Assert.False((await db.Tests.SingleAsync(t => t.Id == testId)).IsPublished);

        await ActAsync(admin, testId, "Restore");
        await using (var db = _factory.CreateDbContext())
        {
            var test = await db.Tests.SingleAsync(t => t.Id == testId);
            Assert.False(test.IsArchived);
            Assert.False(test.IsPublished);
        }
        Assert.Contains(title, WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Tests")));
    }

    [Fact]
    public async Task Duplicating_makes_a_draft_with_the_same_format_that_can_be_deleted()
    {
        var link = await _factory.SeedAssessmentAsync(timeLimitMinutes: 25);
        var testId = await TestIdAsync(link);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        var response = await ActAsync(admin, testId, "Duplicate");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Admin/Tests/Configure/", response.Headers.Location!.OriginalString);

        int copyId;
        await using (var db = _factory.CreateDbContext())
        {
            var source = await db.Tests.SingleAsync(t => t.Id == testId);
            var copy = await db.Tests.Where(t => t.Title == source.Title + " (copy)").SingleAsync();
            copyId = copy.Id;
            Assert.False(copy.IsPublished);
            Assert.Equal((source.SubjectId, source.LevelId, 25), (copy.SubjectId, copy.LevelId, copy.TimeLimitMinutes!.Value));
            var rule = await db.TestFormatRules.SingleAsync(r => r.TestId == copyId);
            Assert.Equal(("MultipleChoice", 2, 1m), (rule.QuestionType, rule.QuestionCount, rule.MarksPerQuestion));
        }

        // The copy was never used, so it can be deleted; the used original can't.
        await TestStaff.PostFormAsync(admin, "/Admin/Tests", new(), $"/Admin/Tests?handler=Delete&id={copyId}");
        await TestStaff.PostFormAsync(admin, "/Admin/Tests", new(), $"/Admin/Tests?handler=Delete&id={testId}");
        await using (var db = _factory.CreateDbContext())
        {
            Assert.False(await db.Tests.AnyAsync(t => t.Id == copyId));
            Assert.False(await db.TestVersions.AnyAsync(v => v.TestId == copyId));
            Assert.True(await db.Tests.AnyAsync(t => t.Id == testId));
        }
    }

    [Fact]
    public async Task Teachers_see_when_an_assessment_they_use_was_unpublished()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Lifecycle Teacher", Roles.Teacher);
        var link = await _factory.SeedAssessmentAsync();
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var testId = await TestIdAsync(link);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        await ActAsync(admin, testId, "Unpublish");

        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var home = WebUtility.HtmlDecode(await client.GetStringAsync("/Teacher"));
        Assert.Contains("An administrator has unpublished this assessment", home);
    }
}
