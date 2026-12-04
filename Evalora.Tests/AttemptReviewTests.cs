using System.Data.Common;
using System.Net;
using System.Text.Json;
using Evalora.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Submitted attempts for the V6 review tests (synthetic students only).</summary>
public static class ReviewSeed
{
    public sealed record Submitted(int AttemptId, int TestId, int TeacherAssessmentId, int CorrectAnswerId, int WrongAnswerId, string StudentEmail);

    /// <summary>
    /// A 2-question, 1-mark-each assessment linked to <paramref name="teacherId"/>,
    /// submitted with question 1 right ("4") and question 2 wrong ("3"): 1 / 2.
    /// Pass <paramref name="link"/> to add another student to the same link.
    /// </summary>
    public static async Task<Submitted> SubmitAsync(EvaloraFactory factory, string teacherId, SeededAssessment? link = null)
    {
        link ??= await factory.SeedAssessmentAsync();
        await using (var db = factory.CreateDbContext())
        {
            var ta = await db.TeacherAssessments.SingleAsync(t => t.Id == link.TeacherAssessmentId);
            ta.TeacherId = teacherId;
            await db.SaveChangesAsync();
        }

        var email = $"student-{Guid.NewGuid():N}@example.test";
        var student = factory.CreateStudentClient();
        var attempt = await StartAsync(student, link.PublicId, email);
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = attempt.Token,
            ["AutoSubmit"] = "false",
            ["ScoreSharingConsent"] = "false",
            [$"Answers[{attempt.QuestionIds[0]}]"] = JsonSerializer.Serialize("4"),
            [$"Answers[{attempt.QuestionIds[1]}]"] = JsonSerializer.Serialize("3")
        };
        var submitted = await student.PostAsync(attempt.TakeUrl + "?handler=Submit", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);

        await using var check = factory.CreateDbContext();
        var row = await check.TestAttempts
            .Include(a => a.Answers).Include(a => a.Questions)
            .SingleAsync(a => a.AttemptPublicId == attempt.AttemptPublicId);
        var right = row.Answers.Single(a => a.IsCorrect);
        var wrong = row.Answers.Single(a => !a.IsCorrect);
        Assert.Equal(1m, row.Score);
        return new Submitted(row.Id, row.TestId, row.TeacherAssessmentId!.Value, right.Id, wrong.Id, email);
    }

    public static string ReviewUrl(int attemptId) => $"/Teacher/AttemptReview/{attemptId}";

    /// <summary>Posts a grade change. The antiforgery token comes from <paramref name="tokenPage"/>.</summary>
    public static async Task<HttpResponseMessage> GradeAsync(HttpClient client, int attemptId, int answerId, string? verdict, string? points,
        string? tokenPage = null, bool fragment = false)
    {
        var page = await client.GetAsync(tokenPage ?? ReviewUrl(attemptId));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractToken(await page.Content.ReadAsStringAsync()),
            ["answerId"] = answerId.ToString()
        };
        if (verdict != null) fields["verdict"] = verdict;
        if (points != null) fields["points"] = points;
        using var request = new HttpRequestMessage(HttpMethod.Post, ReviewUrl(attemptId) + "?handler=Grade")
        {
            Content = new FormUrlEncodedContent(fields)
        };
        if (fragment) request.Headers.Add("X-Evalora-Fragment", "review");
        return await client.SendAsync(request);
    }

    public static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, int attemptId, bool confirm = true, string? tokenPage = null)
    {
        var page = await client.GetAsync(tokenPage ?? ReviewUrl(attemptId));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractToken(await page.Content.ReadAsStringAsync())
        };
        if (confirm) fields["confirmDelete"] = "delete";
        return await client.PostAsync(ReviewUrl(attemptId) + "?handler=Delete", new FormUrlEncodedContent(fields));
    }
}

public class ManualGradingTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ManualGradingTests(EvaloraFactory factory) => _factory = factory;

    private async Task<(ApplicationUser Teacher, HttpClient Client, ReviewSeed.Submitted Attempt)> TeacherWithSubmissionAsync()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Grading Teacher", Roles.Teacher);
        var attempt = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        return (teacher, await TestStaff.SignInAsync(_factory, teacher.UserName!), attempt);
    }

    private async Task<(TestAttempt Attempt, SubmissionAnswer Answer)> LoadAsync(int attemptId, int answerId)
    {
        await using var db = _factory.CreateDbContext();
        var attempt = await db.TestAttempts.Include(a => a.Answers).AsNoTracking().SingleAsync(a => a.Id == attemptId);
        return (attempt, attempt.Answers.Single(a => a.Id == answerId));
    }

    [Fact]
    public async Task Submission_records_the_automatic_grade_as_the_effective_grade()
    {
        var (_, _, s) = await TeacherWithSubmissionAsync();
        await using var db = _factory.CreateDbContext();
        var answers = await db.SubmissionAnswers.Where(a => a.TestAttemptId == s.AttemptId).ToListAsync();

        Assert.All(answers, a =>
        {
            Assert.Equal(a.IsCorrect, a.AutoIsCorrect);
            Assert.Equal(a.AwardedMarks, a.AutoAwardedMarks);
            Assert.False(a.HasManualOverride);
            Assert.Null(a.ManuallyGradedById);
        });
    }

    [Fact]
    public async Task Incorrect_to_correct_recalculates_and_keeps_the_automatic_grade()
    {
        var (teacher, client, s) = await TeacherWithSubmissionAsync();

        var response = await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var (attempt, answer) = await LoadAsync(s.AttemptId, s.WrongAnswerId);
        Assert.True(answer.IsCorrect);
        Assert.Equal(1m, answer.AwardedMarks);
        Assert.False(answer.AutoIsCorrect);
        Assert.Equal(0m, answer.AutoAwardedMarks);
        Assert.True(answer.ManualIsCorrect);
        Assert.Equal(1m, answer.ManualAwardedMarks);
        Assert.Equal(teacher.Id, answer.ManuallyGradedById);
        Assert.NotNull(answer.ManuallyGradedAt);
        Assert.Equal(2m, attempt.Score);
        Assert.Equal(2m, attempt.MaxScore);

        var page = await client.GetStringAsync(ReviewUrl(s));
        Assert.Contains("Manual override", page);
        Assert.Contains("Automatic grade: Incorrect, 0 / 1", page);
        Assert.Contains("100%", page);
    }

    private static string ReviewUrl(ReviewSeed.Submitted s) => ReviewSeed.ReviewUrl(s.AttemptId);

    [Fact]
    public async Task Correct_to_incorrect_recalculates_the_total()
    {
        var (_, client, s) = await TeacherWithSubmissionAsync();

        await ReviewSeed.GradeAsync(client, s.AttemptId, s.CorrectAnswerId, "incorrect", "0");

        var (attempt, answer) = await LoadAsync(s.AttemptId, s.CorrectAnswerId);
        Assert.False(answer.IsCorrect);
        Assert.True(answer.AutoIsCorrect);
        Assert.Equal(1m, answer.AutoAwardedMarks);
        Assert.Equal(0m, attempt.Score);
        Assert.Contains("0%", await client.GetStringAsync(ReviewUrl(s)));
    }

    [Fact]
    public async Task Partial_points_flow_into_the_percentage_and_the_results_list()
    {
        var (_, client, s) = await TeacherWithSubmissionAsync();

        await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "incorrect", "0.5");

        var (attempt, answer) = await LoadAsync(s.AttemptId, s.WrongAnswerId);
        Assert.Equal(0.5m, answer.AwardedMarks);
        Assert.False(answer.IsCorrect);
        Assert.Equal(1.5m, attempt.Score);
        Assert.Contains("75%", await client.GetStringAsync(ReviewUrl(s)));

        // The teacher's results list reads the same stored effective score.
        var results = await client.GetStringAsync($"/Teacher/Results/{s.TeacherAssessmentId}");
        Assert.Contains("1.5", results);
        Assert.Contains("75", results);
    }

    [Theory]
    [InlineData("correct", "-1", "can't be negative")]
    [InlineData("correct", "1.5", "can't be more than")]
    [InlineData("correct", "0.333", "two decimal places")]
    [InlineData("correct", "abc", "as a number")]
    [InlineData("correct", "", "Enter the points")]
    [InlineData(null, "1", "Choose Correct or Incorrect")]
    [InlineData("maybe", "1", "Choose Correct or Incorrect")]
    public async Task Invalid_grades_are_rejected_and_change_nothing(string? verdict, string points, string message)
    {
        var (_, client, s) = await TeacherWithSubmissionAsync();

        var response = await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, verdict, points);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains(message, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        var (attempt, answer) = await LoadAsync(s.AttemptId, s.WrongAnswerId);
        Assert.False(answer.HasManualOverride);
        Assert.Equal(0m, answer.AwardedMarks);
        Assert.Equal(1m, attempt.Score);
    }

    [Fact]
    public async Task An_answer_from_another_attempt_cannot_be_graded_through_this_one()
    {
        var (teacher, client, s) = await TeacherWithSubmissionAsync();
        var other = await ReviewSeed.SubmitAsync(_factory, teacher.Id);

        var response = await ReviewSeed.GradeAsync(client, s.AttemptId, other.WrongAnswerId, "correct", "1");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False((await LoadAsync(other.AttemptId, other.WrongAnswerId)).Answer.HasManualOverride);
    }

    [Fact]
    public async Task Restoring_the_automatic_grade_removes_the_override()
    {
        var (_, client, s) = await TeacherWithSubmissionAsync();
        await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1");

        var page = await client.GetAsync(ReviewUrl(s));
        var reset = await client.PostAsync(ReviewUrl(s) + "?handler=ResetGrade", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractToken(await page.Content.ReadAsStringAsync()),
            ["answerId"] = s.WrongAnswerId.ToString()
        }));

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        var (attempt, answer) = await LoadAsync(s.AttemptId, s.WrongAnswerId);
        Assert.False(answer.HasManualOverride);
        Assert.False(answer.IsCorrect);
        Assert.Equal(0m, answer.AwardedMarks);
        Assert.Equal(1m, attempt.Score);
    }

    [Fact]
    public async Task Overrides_survive_signing_out_and_back_in()
    {
        var (teacher, client, s) = await TeacherWithSubmissionAsync();
        await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1");

        var fresh = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var page = await fresh.GetStringAsync(ReviewUrl(s));

        Assert.Contains("Manual override", page);
        Assert.Contains("100%", page);
    }

    [Fact]
    public async Task Script_requests_get_the_updated_summary_and_card()
    {
        var (_, client, s) = await TeacherWithSubmissionAsync();

        var ok = await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1", fragment: true);
        var html = await ok.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("id=\"review-summary\"", html);
        Assert.Contains($"data-review-card=\"{s.WrongAnswerId}\"", html);
        Assert.Contains("Grade saved.", html);
        Assert.DoesNotContain("<html", html);

        var bad = await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "5", fragment: true);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        Assert.Contains("aria-invalid=\"true\"", await bad.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Grade_changes_are_recorded_in_the_activity_log_without_answer_content()
    {
        var (teacher, client, s) = await TeacherWithSubmissionAsync();
        await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1");

        await using var db = _factory.CreateDbContext();
        var entry = await db.AdminActivities.SingleAsync(a => a.Action == "attempt.grade" && a.TargetId == s.AttemptId.ToString());
        Assert.Equal(teacher.Id, entry.ActorId);
        Assert.DoesNotContain(s.StudentEmail, entry.Summary);
        Assert.Contains("incorrect, 0/1 to correct, 1/1", entry.Summary);
    }
}

public class AttemptReviewPermissionTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public AttemptReviewPermissionTests(EvaloraFactory factory) => _factory = factory;

    private async Task<bool> ExistsAsync(int attemptId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TestAttempts.AnyAsync(a => a.Id == attemptId);
    }

    private async Task<bool> OverriddenAsync(int answerId)
    {
        await using var db = _factory.CreateDbContext();
        return (await db.SubmissionAnswers.SingleAsync(a => a.Id == answerId)).ManualIsCorrect != null;
    }

    [Fact]
    public async Task A_teacher_cannot_see_grade_or_delete_another_teachers_submission()
    {
        var owner = await TestStaff.CreateAsync(_factory, "Owner Teacher", Roles.Teacher);
        var intruder = await TestStaff.CreateAsync(_factory, "Other Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, owner.Id);
        var client = await TestStaff.SignInAsync(_factory, intruder.UserName!);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(ReviewSeed.ReviewUrl(s.AttemptId))).StatusCode);

        var grade = await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1", tokenPage: "/Teacher");
        Assert.Equal(HttpStatusCode.NotFound, grade.StatusCode);
        Assert.False(await OverriddenAsync(s.WrongAnswerId));

        var delete = await ReviewSeed.DeleteAsync(client, s.AttemptId, tokenPage: "/Teacher");
        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.True(await ExistsAsync(s.AttemptId));

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.AdminActivities.AnyAsync(a => a.Action == "attempt.deleted" && a.TargetId == s.AttemptId.ToString()));
    }

    [Fact]
    public async Task The_assigned_teacher_can_grade_and_delete()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Assigned Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);

        Assert.Equal(HttpStatusCode.Redirect, (await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1")).StatusCode);
        Assert.True(await OverriddenAsync(s.WrongAnswerId));

        var delete = await ReviewSeed.DeleteAsync(client, s.AttemptId);
        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.Equal($"/Teacher/Results/{s.TeacherAssessmentId}", delete.Headers.Location!.OriginalString);
        Assert.False(await ExistsAsync(s.AttemptId));
    }

    [Fact]
    public async Task An_admin_can_grade_and_delete_any_submission()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Some Teacher", Roles.Teacher);
        var admin = await TestStaff.CreateAsync(_factory, "Plain Admin", Roles.Admin);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, admin.UserName!);

        Assert.Equal(HttpStatusCode.Redirect, (await ReviewSeed.GradeAsync(client, s.AttemptId, s.CorrectAnswerId, "incorrect", "0")).StatusCode);
        Assert.True(await OverriddenAsync(s.CorrectAnswerId));

        var delete = await ReviewSeed.DeleteAsync(client, s.AttemptId);
        Assert.Equal($"/Admin/Tests/Results?id={s.TestId}", delete.Headers.Location!.OriginalString);
        Assert.False(await ExistsAsync(s.AttemptId));
    }

    [Fact]
    public async Task The_super_admin_can_grade_and_delete_any_submission()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Another Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        var client = await TestStaff.SignInSuperAdminAsync(_factory);

        Assert.Equal(HttpStatusCode.Redirect, (await ReviewSeed.GradeAsync(client, s.AttemptId, s.WrongAnswerId, "correct", "1")).StatusCode);
        Assert.True(await OverriddenAsync(s.WrongAnswerId));
        Assert.Equal(HttpStatusCode.Redirect, (await ReviewSeed.DeleteAsync(client, s.AttemptId)).StatusCode);
        Assert.False(await ExistsAsync(s.AttemptId));
    }

    [Fact]
    public async Task Signed_out_users_and_forged_requests_are_refused()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Target Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);

        // Not signed in: sent to sign-in, nothing changes.
        var anonymous = TestStaff.NewClient(_factory);
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["answerId"] = s.WrongAnswerId.ToString(), ["verdict"] = "correct", ["points"] = "1", ["confirmDelete"] = "delete"
        });
        var grade = await anonymous.PostAsync(ReviewSeed.ReviewUrl(s.AttemptId) + "?handler=Grade", form);
        var delete = await anonymous.PostAsync(ReviewSeed.ReviewUrl(s.AttemptId) + "?handler=Delete", form);
        Assert.True(grade.StatusCode is HttpStatusCode.BadRequest || TestStaff.IsSignInRedirect(grade));
        Assert.True(delete.StatusCode is HttpStatusCode.BadRequest || TestStaff.IsSignInRedirect(delete));

        // Signed in as the owner but without an antiforgery token.
        var owner = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var forged = await owner.PostAsync(ReviewSeed.ReviewUrl(s.AttemptId) + "?handler=Delete", form);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);

        Assert.False(await OverriddenAsync(s.WrongAnswerId));
        Assert.True(await ExistsAsync(s.AttemptId));
    }
}

public class SubmissionDeletionTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public SubmissionDeletionTests(EvaloraFactory factory) => _factory = factory;

    private sealed record Counts(int Questions, int Options, int Accepted, int Tests, int Versions, int VersionQuestions, int Links, int Users, int Rules);

    private async Task<Counts> SharedCountsAsync()
    {
        await using var db = _factory.CreateDbContext();
        return new Counts(
            await db.Questions.CountAsync(), await db.QuestionOptions.CountAsync(), await db.QuestionAcceptedAnswers.CountAsync(),
            await db.Tests.CountAsync(), await db.TestVersions.CountAsync(), await db.TestVersionQuestions.CountAsync(),
            await db.TeacherAssessments.CountAsync(), await db.Users.CountAsync(), await db.TestFormatRules.CountAsync());
    }

    [Fact]
    public async Task Deleting_removes_only_that_attempt_and_its_own_records()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Deleting Teacher", Roles.Teacher);
        var target = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        // A second student on the same link.
        SeededAssessment sameLink;
        await using (var db = _factory.CreateDbContext())
        {
            var ta = await db.TeacherAssessments.SingleAsync(t => t.Id == target.TeacherAssessmentId);
            sameLink = new SeededAssessment(ta.Id, ta.PublicId);
        }
        var neighbour = await ReviewSeed.SubmitAsync(_factory, teacher.Id, sameLink);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var before = await SharedCountsAsync();

        var response = await ReviewSeed.DeleteAsync(client, target.AttemptId);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            Assert.False(await db.TestAttempts.AnyAsync(a => a.Id == target.AttemptId));
            Assert.False(await db.AttemptQuestions.AnyAsync(q => q.TestAttemptId == target.AttemptId));
            Assert.False(await db.SubmissionAnswers.AnyAsync(a => a.TestAttemptId == target.AttemptId));

            // The other student's attempt is untouched.
            var other = await db.TestAttempts.Include(a => a.Answers).Include(a => a.Questions).SingleAsync(a => a.Id == neighbour.AttemptId);
            Assert.Equal(2, other.Answers.Count);
            Assert.Equal(2, other.Questions.Count);
            Assert.Equal(1m, other.Score);

            // Minimal audit entry: actor, time, attempt id; no student details.
            var entry = await db.AdminActivities.SingleAsync(a => a.Action == "attempt.deleted" && a.TargetId == target.AttemptId.ToString());
            Assert.Equal(teacher.Id, entry.ActorId);
            Assert.Equal("TestAttempt", entry.TargetType);
            Assert.DoesNotContain(target.StudentEmail, entry.Summary);
            Assert.DoesNotContain("Student ", entry.Summary);
        }
        Assert.Equal(before, await SharedCountsAsync());

        // Gone from the teacher's results and dashboard; the neighbour stays.
        var results = await client.GetStringAsync($"/Teacher/Results/{target.TeacherAssessmentId}");
        Assert.DoesNotContain(target.StudentEmail, results);
        Assert.Contains(neighbour.StudentEmail, results);
        Assert.DoesNotContain(target.StudentEmail, await client.GetStringAsync("/Teacher"));

        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var adminResults = await admin.GetStringAsync($"/Admin/Tests/Results?id={target.TestId}");
        Assert.DoesNotContain(target.StudentEmail, adminResults);
        Assert.Contains(neighbour.StudentEmail, adminResults);
        Assert.DoesNotContain(target.StudentEmail, await admin.GetStringAsync("/Admin"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(ReviewSeed.ReviewUrl(target.AttemptId))).StatusCode);
    }

    [Fact]
    public async Task Deletion_requires_explicit_confirmation()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Careful Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);

        var response = await ReviewSeed.DeleteAsync(client, s.AttemptId, confirm: false);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("confirm=delete", response.Headers.Location!.OriginalString);
        await using var db = _factory.CreateDbContext();
        Assert.True(await db.TestAttempts.AnyAsync(a => a.Id == s.AttemptId));
    }

    [Fact]
    public async Task The_confirmation_lists_the_student_assessment_and_date()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Dialog Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);

        var html = WebUtility.HtmlDecode(await client.GetStringAsync(ReviewSeed.ReviewUrl(s.AttemptId) + "?confirm=delete"));
        var start = html.LastIndexOf("<dialog", html.IndexOf("id=\"delete-dialog\"", StringComparison.Ordinal), StringComparison.Ordinal);
        var dialog = html[start..html.IndexOf("</dialog>", start, StringComparison.Ordinal)];

        // Shown without script when the page is opened with ?confirm=delete.
        Assert.Contains("open=\"open\"", dialog[..dialog.IndexOf('>')]);
        Assert.Contains("Student " + s.StudentEmail, dialog);
        Assert.Contains(s.StudentEmail, dialog);
        Assert.Contains("Arithmetic", dialog);
        Assert.Contains("Submitted", dialog);
        Assert.Contains("permanent and can't be undone", dialog);
    }

    [Fact]
    public async Task Repeated_and_concurrent_deletes_are_handled_safely()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Double Click Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(_factory, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);

        // Two requests at once, each with a valid token.
        var page = await client.GetStringAsync(ReviewSeed.ReviewUrl(s.AttemptId));
        var token = ExtractToken(page);
        FormUrlEncodedContent Form() => new(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["confirmDelete"] = "delete",
            ["testId"] = s.TestId.ToString(), ["teacherAssessmentId"] = s.TeacherAssessmentId.ToString()
        });
        var url = ReviewSeed.ReviewUrl(s.AttemptId) + "?handler=Delete";
        var responses = await Task.WhenAll(client.PostAsync(url, Form()), client.PostAsync(url, Form()));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Redirect, r.StatusCode));
        Assert.All(responses, r => Assert.Equal($"/Teacher/Results/{s.TeacherAssessmentId}", r.Headers.Location!.OriginalString));

        // And once more after it's gone.
        var again = await client.PostAsync(url, Form());
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.TestAttempts.AnyAsync(a => a.Id == s.AttemptId));
        Assert.Equal(1, await db.AdminActivities.CountAsync(a => a.Action == "attempt.deleted" && a.TargetId == s.AttemptId.ToString()));
    }
}

/// <summary>Fails the final DELETE of an attempt row, to prove the earlier deletes roll back.</summary>
public sealed class FailAttemptDeleteInterceptor : DbCommandInterceptor
{
    public static volatile bool Armed;

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Armed && command.CommandText.Contains("DELETE FROM evalora.\"TestAttempts\"", StringComparison.Ordinal))
            throw new InvalidOperationException("Simulated failure while deleting the attempt row.");
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public class FailingDeleteFactory : EvaloraFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
            services.ConfigureDbContext<Evalora.Data.EvaloraDbContext>(o => o.AddInterceptors(new FailAttemptDeleteInterceptor())));
    }
}

public class SubmissionDeletionRollbackTests(FailingDeleteFactory factory) : IClassFixture<FailingDeleteFactory>
{
    [Fact]
    public async Task A_failure_part_way_rolls_back_the_whole_deletion()
    {
        var teacher = await TestStaff.CreateAsync(factory, "Rollback Teacher", Roles.Teacher);
        var s = await ReviewSeed.SubmitAsync(factory, teacher.Id);
        var client = await TestStaff.SignInAsync(factory, teacher.UserName!);

        HttpResponseMessage response;
        FailAttemptDeleteInterceptor.Armed = true;
        try
        {
            response = await ReviewSeed.DeleteAsync(client, s.AttemptId);
        }
        finally
        {
            FailAttemptDeleteInterceptor.Armed = false;
        }

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ReviewSeed.ReviewUrl(s.AttemptId), response.Headers.Location!.OriginalString);
        await using var db = factory.CreateDbContext();
        Assert.True(await db.TestAttempts.AnyAsync(a => a.Id == s.AttemptId));
        Assert.Equal(2, await db.AttemptQuestions.CountAsync(q => q.TestAttemptId == s.AttemptId));
        Assert.Equal(2, await db.SubmissionAnswers.CountAsync(a => a.TestAttemptId == s.AttemptId));
        Assert.False(await db.AdminActivities.AnyAsync(a => a.Action == "attempt.deleted" && a.TargetId == s.AttemptId.ToString()));
    }
}
