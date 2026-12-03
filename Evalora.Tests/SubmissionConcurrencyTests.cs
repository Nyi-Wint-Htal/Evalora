using System.Net;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

public class SubmissionConcurrencyTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public SubmissionConcurrencyTests(EvaloraFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Parallel_autosaves_never_fail_and_keep_one_answer_per_question()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "autosave@example.test");

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(i => SaveAsync(client, attempt, i % 2 == 0 ? "3" : "4")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        await using var context = _factory.CreateDbContext();
        var stored = await context.TestAttempts.SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);
        var answers = await context.SubmissionAnswers.Where(a => a.TestAttemptId == stored.Id).ToListAsync();

        Assert.Equal(attempt.QuestionIds.Count, answers.Count);
        Assert.NotNull(stored.LastSavedAt);
    }

    [Fact]
    public async Task Autosave_racing_submit_never_changes_marks_after_grading()
    {
        var seeded = await _factory.SeedAssessmentAsync();

        for (var i = 0; i < 15; i++)
        {
            var client = _factory.CreateStudentClient();
            var attempt = await StartAsync(client, seeded.PublicId, $"race{i}@example.test");

            var tasks = new List<Task<HttpResponseMessage>>
            {
                SaveAsync(client, attempt, "3"),
                SubmitAsync(client, attempt, "4"),
                SaveAsync(client, attempt, "3"),
                SaveAsync(client, attempt, "3")
            };
            var responses = await Task.WhenAll(tasks);

            Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);

            await using var context = _factory.CreateDbContext();
            var stored = await context.TestAttempts
                .Include(a => a.Answers)
                .SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);

            Assert.True(stored.IsCompleted);
            // Every answer row agrees with the attempt total, and the
            // submitted (correct) answer is what was graded.
            Assert.Equal(stored.Score, stored.Answers.Sum(a => a.AwardedMarks));
            Assert.Equal(stored.MaxScore, stored.Score);
            Assert.All(stored.Answers, a => Assert.Equal("\"4\"", a.AnswerDataJson));
        }
    }

    [Fact]
    public async Task Parallel_submits_grade_once()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "double@example.test");

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(i => SubmitAsync(client, attempt, i == 0 ? "4" : "3")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Redirect, r.StatusCode));
        Assert.All(responses, r => Assert.Contains("/Assessments/Results/", r.Headers.Location!.OriginalString));

        await using var context = _factory.CreateDbContext();
        var stored = await context.TestAttempts
            .Include(a => a.Answers)
            .SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);

        var submittedAt = stored.SubmittedAt;

        // A later submit changes nothing.
        var again = await SubmitAsync(client, attempt, "3");
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);

        await using var recheck = _factory.CreateDbContext();
        var after = await recheck.TestAttempts.SingleAsync(a => a.Id == stored.Id);
        Assert.Equal(submittedAt, after.SubmittedAt);
        Assert.Equal(stored.Score, after.Score);
        Assert.Equal(stored.Score, stored.Answers.Sum(a => a.AwardedMarks));
    }

    [Fact]
    public async Task Parallel_starts_with_the_same_email_create_one_attempt()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var clients = Enumerable.Range(0, 5).Select(_ => _factory.CreateStudentClient()).ToList();

        var responses = await Task.WhenAll(
            clients.Select(c => PostStartAsync(c, seeded.PublicId, "same@example.test")));

        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        // At least one browser got the attempt; the others are asked for
        // the resume code instead of creating a duplicate.
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Redirect);

        await using var context = _factory.CreateDbContext();
        Assert.Equal(1, await context.TestAttempts.CountAsync(a =>
            a.TeacherAssessmentId == seeded.TeacherAssessmentId &&
            a.NormalizedEmail == "SAME@EXAMPLE.TEST"));
    }

    [Fact]
    public async Task Automatic_submission_within_grace_period_is_accepted()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "grace@example.test");

        await SetDeadlineAsync(attempt, DateTime.UtcNow.AddSeconds(-30));

        var response = await SubmitAsync(client, attempt, "4", autoSubmit: true);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var stored = await LoadAsync(attempt);
        Assert.True(stored.IsCompleted);
        Assert.Equal(stored.MaxScore, stored.Score);
    }

    [Fact]
    public async Task Automatic_submission_after_grace_period_uses_autosaved_answers_only()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "late@example.test");

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, attempt, "3")).StatusCode);

        await SetDeadlineAsync(attempt, DateTime.UtcNow.AddMinutes(-10));

        // A tampered "automatic" submission long after the deadline.
        var response = await SubmitAsync(client, attempt, "4", autoSubmit: true);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var stored = await LoadAsync(attempt);
        Assert.True(stored.IsCompleted);
        Assert.Equal(0m, stored.Score);
    }

    [Fact]
    public async Task Manual_submission_after_deadline_uses_autosaved_answers_only()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "manual-late@example.test");

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, attempt, "4")).StatusCode);
        await SetDeadlineAsync(attempt, DateTime.UtcNow.AddSeconds(-10));

        var response = await SubmitAsync(client, attempt, "3", autoSubmit: false);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var stored = await LoadAsync(attempt);
        Assert.Equal(stored.MaxScore, stored.Score);
    }

    [Fact]
    public async Task Opening_an_expired_attempt_after_grace_finalises_it()
    {
        var seeded = await _factory.SeedAssessmentAsync();
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "expired@example.test");

        await SetDeadlineAsync(attempt, DateTime.UtcNow.AddSeconds(-30));

        // Within grace: the page still renders so the browser can auto-submit.
        var withinGrace = await client.GetAsync(attempt.TakeUrl);
        Assert.Equal(HttpStatusCode.OK, withinGrace.StatusCode);
        Assert.False((await LoadAsync(attempt)).IsCompleted);

        await SetDeadlineAsync(attempt, DateTime.UtcNow.AddMinutes(-5));

        var afterGrace = await client.GetAsync(attempt.TakeUrl);
        Assert.Equal(HttpStatusCode.Redirect, afterGrace.StatusCode);
        Assert.True((await LoadAsync(attempt)).IsCompleted);
    }

    [Fact]
    public async Task Untimed_assessment_supports_autosave()
    {
        var seeded = await _factory.SeedAssessmentAsync(timeLimitMinutes: null);
        var client = _factory.CreateStudentClient();
        var attempt = await StartAsync(client, seeded.PublicId, "untimed@example.test");

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, attempt, "4")).StatusCode);

        // A refresh restores the saved answers.
        var html = await client.GetStringAsync(attempt.TakeUrl);
        Assert.Contains("value=\"&quot;4&quot;\"", html);
    }

    private async Task SetDeadlineAsync(StartedAttempt attempt, DateTime deadline)
    {
        await using var context = _factory.CreateDbContext();
        await context.TestAttempts
            .Where(a => a.AttemptPublicId == attempt.AttemptPublicId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeadlineAt, deadline));
    }

    private async Task<Evalora.Models.TestAttempt> LoadAsync(StartedAttempt attempt)
    {
        await using var context = _factory.CreateDbContext();
        return await context.TestAttempts.AsNoTracking()
            .SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);
    }
}
