using System.Net;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

public class AssessmentSecurityTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public AssessmentSecurityTests(EvaloraFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_endpoint_responds_without_database_work()
    {
        var client = _factory.CreateStudentClient();
        var response = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var ready = await client.GetAsync("/healthz/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task Student_pages_send_no_store_and_noindex_headers()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();

        var response = await client.GetAsync($"/Assessments/Start/{seeded.PublicId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
    }

    [Fact]
    public async Task Other_browser_cannot_open_save_submit_or_view_results_of_an_attempt()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var owner = _factory.CreateStudentClient();
        var attempt = await StartAsync(owner, seeded.PublicId, "owner@example.test");

        var intruder = _factory.CreateStudentClient();
        var intruderPage = await intruder.GetStringAsync($"/Assessments/Start/{seeded.PublicId}");
        var intruderAttempt = attempt with { Token = ExtractToken(intruderPage) };

        // Take page shows guidance, never the questions.
        var take = await intruder.GetStringAsync(attempt.TakeUrl);
        Assert.Contains("not open in this browser", take);
        Assert.DoesNotContain("data-question-id=", take);
        Assert.DoesNotContain("What is 2 + 2", take);

        // Autosave is refused.
        var save = await SaveAsync(intruder, intruderAttempt, "3");
        Assert.Equal(HttpStatusCode.Forbidden, save.StatusCode);

        // Submit is refused (redirected back to the guidance page).
        var submit = await SubmitAsync(intruder, intruderAttempt, "3");
        Assert.Equal(HttpStatusCode.Redirect, submit.StatusCode);
        Assert.Contains("/Assessments/Take/", submit.Headers.Location!.OriginalString);

        await using var context = _factory.CreateDbContext();
        var stored = await context.TestAttempts.SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);
        Assert.False(stored.IsCompleted);
        Assert.Equal(0, await context.SubmissionAnswers.CountAsync(a => a.TestAttemptId == stored.Id));

        // The owner submits; the intruder still cannot see the result page.
        var ownerSubmit = await SubmitAsync(owner, attempt, "4");
        Assert.Equal(HttpStatusCode.Redirect, ownerSubmit.StatusCode);

        var resultsUrl = ownerSubmit.Headers.Location!.OriginalString;
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(resultsUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync(resultsUrl)).StatusCode);
    }

    [Fact]
    public async Task Resume_on_another_device_requires_the_resume_code()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var first = _factory.CreateStudentClient();
        var attempt = await StartAsync(first, seeded.PublicId, "resume@example.test");

        var second = _factory.CreateStudentClient();

        // Email alone is not enough.
        var noCode = await PostStartAsync(second, seeded.PublicId, "RESUME@example.test");
        Assert.Equal(HttpStatusCode.OK, noCode.StatusCode);
        Assert.Contains("Enter your resume code", await noCode.Content.ReadAsStringAsync());

        // Wrong code is rejected and counted.
        var wrong = await PostStartAsync(second, seeded.PublicId, "resume@example.test", "AAAA-AAAA");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("resume code is not correct", await wrong.Content.ReadAsStringAsync());

        await using (var context = _factory.CreateDbContext())
        {
            var stored = await context.TestAttempts.SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);
            Assert.Equal(1, stored.FailedResumeAttempts);
            // Only hashes are stored.
            Assert.DoesNotContain(attempt.ResumeCode.Replace("-", ""), stored.ResumeCodeHash);
        }

        // Correct code (any case/format) moves the attempt to this browser.
        var right = await PostStartAsync(
            second, seeded.PublicId, "resume@example.test", attempt.ResumeCode.ToLowerInvariant());
        Assert.Equal(HttpStatusCode.Redirect, right.StatusCode);
        Assert.Equal(attempt.TakeUrl, right.Headers.Location!.OriginalString);

        var resumed = await OpenTakeAsync(second, attempt.TakeUrl);
        Assert.Equal(attempt.ResumeCode, resumed.ResumeCode);

        // The first browser has lost access.
        var firstTake = await first.GetStringAsync(attempt.TakeUrl);
        Assert.Contains("not open in this browser", firstTake);
    }

    [Fact]
    public async Task Resume_is_blocked_after_too_many_wrong_codes_until_teacher_issues_new_code()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var first = _factory.CreateStudentClient();
        var attempt = await StartAsync(first, seeded.PublicId, "locked@example.test");

        await using (var context = _factory.CreateDbContext())
        {
            await context.TestAttempts
                .Where(a => a.AttemptPublicId == attempt.AttemptPublicId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.FailedResumeAttempts, 10));
        }

        var second = _factory.CreateStudentClient();
        var blocked = await PostStartAsync(second, seeded.PublicId, "locked@example.test", attempt.ResumeCode);
        Assert.Equal(HttpStatusCode.OK, blocked.StatusCode);
        Assert.Contains("Too many incorrect resume codes", await blocked.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Closed_link_accepts_no_new_attempts()
    {
        var seeded = await _factory.SeedAssessmentAsync();

        await using (var context = _factory.CreateDbContext())
        {
            await context.TeacherAssessments
                .Where(t => t.Id == seeded.TeacherAssessmentId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsOpen, false));
        }

        var client = _factory.CreateStudentClient();
        var page = await client.GetStringAsync($"/Assessments/Start/{seeded.PublicId}");
        Assert.Contains("currently closed", page);

        await using var check = _factory.CreateDbContext();
        Assert.False(await check.TestAttempts.AnyAsync(a => a.TeacherAssessmentId == seeded.TeacherAssessmentId));
    }

    [Fact]
    public async Task Answer_keys_are_not_sent_to_the_browser()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "keys@example.test");

        var html = await client.GetStringAsync(attempt.TakeUrl);
        Assert.DoesNotContain("acceptedAnswers", html);
        Assert.DoesNotContain("AnswerKeyJson", html);
    }

    [Fact]
    public async Task Subject_names_are_unique_regardless_of_case()
    {
        await using var context = _factory.CreateDbContext();
        context.Subjects.Add(new Subject { Name = "Physics" });
        await context.SaveChangesAsync();

        context.Subjects.Add(new Subject { Name = "PHYSICS" });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Data_protection_keys_are_stored_in_the_database()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        await StartAsync(client, seeded.PublicId, "dp@example.test");

        await using var context = _factory.CreateDbContext();
        Assert.True(await context.DataProtectionKeys.AnyAsync());
    }
}
