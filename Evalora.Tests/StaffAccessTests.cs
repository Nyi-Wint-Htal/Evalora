using System.Net;
using System.Text.RegularExpressions;
using Evalora.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

// Roles, ownership and dashboard isolation for staff pages.
public class StaffAccessTests : IClassFixture<EvaloraFactory>
{
    private const string Password = "StaffPass123";
    private readonly EvaloraFactory _factory;

    public StaffAccessTests(EvaloraFactory factory) => _factory = factory;

    private async Task<ApplicationUser> CreateStaffAsync(string role, string name)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, FullName = name, IsActive = true };
        var created = await users.CreateAsync(user, Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri("https://localhost")
    });

    private async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = NewClient();
        var page = await client.GetStringAsync("/Identity/Account/Login");
        var response = await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractToken(page),
            ["Input.Email"] = email,
            ["Input.Password"] = password
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    // A published assessment linked to the given teacher, with one
    // submitted attempt by a student with a recognisable name.
    private async Task<(SeededAssessment Link, int TestId, int AttemptId)> SeedLinkWithSubmissionAsync(string teacherId, string studentEmail)
    {
        var seeded = await _factory.SeedAssessmentAsync();
        int testId;
        await using (var db = _factory.CreateDbContext())
        {
            var link = await db.TeacherAssessments.SingleAsync(t => t.Id == seeded.TeacherAssessmentId);
            link.TeacherId = teacherId;
            testId = link.TestId;
            await db.SaveChangesAsync();
        }

        var student = _factory.CreateStudentClient();
        var attempt = await StartAsync(student, seeded.PublicId, studentEmail);
        var submitted = await SubmitAsync(student, attempt, "4");
        Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);

        await using var check = _factory.CreateDbContext();
        var attemptId = await check.TestAttempts.Where(a => a.AttemptPublicId == attempt.AttemptPublicId).Select(a => a.Id).SingleAsync();
        return (seeded, testId, attemptId);
    }

    private static bool IsAccessDenied(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Forbidden ||
        (response.StatusCode == HttpStatusCode.Redirect &&
         response.Headers.Location!.OriginalString.Contains("/Identity/Account/AccessDenied"));

    [Theory]
    [InlineData("/Admin")]
    [InlineData("/Admin/Tests")]
    [InlineData("/Teacher")]
    public async Task Anonymous_visitors_are_sent_to_sign_in(string path)
    {
        var response = await NewClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Teachers_cannot_open_any_admin_page_including_assessment_authoring()
    {
        var teacher = await CreateStaffAsync("Teacher", "Teacher One");
        var (_, testId, _) = await SeedLinkWithSubmissionAsync(teacher.Id, $"s-{Guid.NewGuid():N}@example.test");
        var client = await SignInAsync(teacher.Email!);

        var paths = new[]
        {
            "/Admin", "/Admin/Tests", "/Admin/Tests/Create", $"/Admin/Tests/Configure/{testId}",
            $"/Admin/Tests/Review?id={testId}", $"/Admin/Tests/Preview?id={testId}", $"/Admin/Tests/Results?id={testId}",
            "/Admin/Questions", "/Admin/Questions/Create", "/Admin/Subjects", "/Admin/Levels",
            "/Admin/Teachers", "/Admin/Teachers/Create"
        };
        foreach (var path in paths)
        {
            var response = await client.GetAsync(path);
            Assert.True(IsAccessDenied(response), $"{path} returned {(int)response.StatusCode} for a teacher");
        }

        // Posting to the authoring handlers is refused as well.
        var create = await client.PostAsync("/Admin/Tests/Create", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.True(create.StatusCode is HttpStatusCode.BadRequest || IsAccessDenied(create),
            $"POST /Admin/Tests/Create returned {(int)create.StatusCode} for a teacher");
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Tests.AnyAsync(t => t.CreatedByUserId == teacher.Id));
    }

    [Fact]
    public async Task Admin_can_open_every_admin_page()
    {
        var teacher = await CreateStaffAsync("Teacher", "Teacher For Admin");
        var (_, testId, attemptId) = await SeedLinkWithSubmissionAsync(teacher.Id, $"s-{Guid.NewGuid():N}@example.test");
        int questionId;
        await using (var db = _factory.CreateDbContext())
            questionId = await db.Questions.Select(q => q.Id).FirstAsync();

        var client = await SignInAsync("admin@example.test", "TestAdmin123");
        var paths = new[]
        {
            "/Admin", "/Admin/Tests", "/Admin/Tests/Create", $"/Admin/Tests/Configure/{testId}",
            $"/Admin/Tests/Review?id={testId}", $"/Admin/Tests/Preview?id={testId}", $"/Admin/Tests/Results?id={testId}",
            "/Admin/Questions", "/Admin/Questions/Create", $"/Admin/Questions/Edit/{questionId}",
            "/Admin/Subjects", "/Admin/Levels", "/Admin/Teachers", "/Admin/Teachers/Create",
            $"/Teacher/AttemptReview/{attemptId}"
        };
        foreach (var path in paths)
        {
            var response = await client.GetAsync(path);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} returned {(int)response.StatusCode} for the admin");
            var html = await response.Content.ReadAsStringAsync();
            Assert.Equal(1, Regex.Matches(html, "<h1[ >]").Count);
        }
    }

    [Fact]
    public async Task Teachers_only_see_their_own_links_results_and_attempts()
    {
        var mine = await CreateStaffAsync("Teacher", "Teacher Mine");
        var other = await CreateStaffAsync("Teacher", "Teacher Other");
        var ownStudent = $"own-{Guid.NewGuid():N}@example.test";
        var otherStudent = $"other-{Guid.NewGuid():N}@example.test";
        var own = await SeedLinkWithSubmissionAsync(mine.Id, ownStudent);
        var foreign = await SeedLinkWithSubmissionAsync(other.Id, otherStudent);

        var client = await SignInAsync(mine.Email!);

        var dashboard = await client.GetStringAsync("/Teacher");
        Assert.Contains("Student " + ownStudent, dashboard);
        Assert.DoesNotContain(otherStudent, dashboard);

        var ownResults = await client.GetAsync($"/Teacher/Results/{own.Link.TeacherAssessmentId}");
        Assert.Equal(HttpStatusCode.OK, ownResults.StatusCode);
        Assert.Contains(ownStudent, await ownResults.Content.ReadAsStringAsync());

        var foreignResults = await client.GetAsync($"/Teacher/Results/{foreign.Link.TeacherAssessmentId}");
        Assert.Equal(HttpStatusCode.NotFound, foreignResults.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/Teacher/AttemptReview/{own.AttemptId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Teacher/AttemptReview/{foreign.AttemptId}")).StatusCode);
    }

    [Fact]
    public async Task Deactivated_staff_are_signed_out_on_their_next_request()
    {
        var teacher = await CreateStaffAsync("Teacher", "Teacher Leaving");
        var client = await SignInAsync(teacher.Email!);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Teacher")).StatusCode);

        await using (var db = _factory.CreateDbContext())
        {
            var user = await db.Users.SingleAsync(u => u.Id == teacher.Id);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/Teacher");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Identity/Account/Login", response.Headers.Location!.OriginalString);
    }
}
