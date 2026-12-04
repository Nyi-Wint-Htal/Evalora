using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Evalora.Models;
using Evalora.Services.Onboarding;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.TestStaff;

namespace Evalora.Tests;

// Onboarding tours: which tours each role gets, first-visit auto start,
// persisted completion, replay and skip, validation, and that every step
// points at a real page and element.
public class OnboardingTests : IClassFixture<EvaloraFactory>
{
    private static readonly Regex DataRegex = new(
        "<script type=\"application/json\" id=\"ev-tour-data\">(.*?)</script>", RegexOptions.Singleline | RegexOptions.Compiled);

    private readonly EvaloraFactory _factory;
    public OnboardingTests(EvaloraFactory factory) => _factory = factory;

    private sealed record TourData(string? Auto, List<string> Tours, JsonElement Root);

    private static async Task<TourData?> TourDataAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var match = DataRegex.Match(await response.Content.ReadAsStringAsync());
        if (!match.Success) return null;
        var root = JsonDocument.Parse(match.Groups[1].Value).RootElement.Clone();
        var auto = root.GetProperty("auto").ValueKind == JsonValueKind.Null ? null : root.GetProperty("auto").GetString();
        var tours = root.GetProperty("tours").EnumerateArray().Select(t => t.GetProperty("key").GetString()!).ToList();
        return new TourData(auto, tours, root);
    }

    private static Task<HttpResponseMessage> RecordAsync(HttpClient client, string tour, string outcome) =>
        PostFormAsync(client, "/Help", new() { ["tour"] = tour, ["outcome"] = outcome }, "/Help?handler=Record");

    private async Task<List<UserTourProgress>> RowsAsync(string userId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.UserTourProgress.AsNoTracking().Where(p => p.UserId == userId).ToListAsync();
    }

    private async Task<(ApplicationUser User, HttpClient Client)> NewStaffAsync(params string[] roles)
    {
        var user = await CreateAsync(_factory, "Tour " + Guid.NewGuid().ToString("N")[..4], roles);
        return (user, await SignInAsync(_factory, user.UserName!));
    }

    [Fact]
    public async Task Each_role_gets_its_own_tours_and_first_visit_starts_them()
    {
        var (_, teacher) = await NewStaffAsync(Roles.Teacher);
        var t = await TourDataAsync(teacher, "/Teacher");
        Assert.Equal(["teacher"], t!.Tours);
        Assert.Equal("teacher", t.Auto);

        var (_, admin) = await NewStaffAsync(Roles.Admin);
        var a = await TourDataAsync(admin, "/Admin");
        Assert.Equal(["admin"], a!.Tours);
        Assert.Equal("admin", a.Auto);

        var super = await SignInSuperAdminAsync(_factory);
        var s = await TourDataAsync(super, "/Admin");
        Assert.Equal(["admin", "superadmin"], s!.Tours);
    }

    [Fact]
    public async Task Tours_only_start_on_their_first_page()
    {
        var (_, teacher) = await NewStaffAsync(Roles.Teacher);
        Assert.Null((await TourDataAsync(teacher, "/Identity/Account/Manage"))!.Auto);
        Assert.Null((await TourDataAsync(teacher, "/Help"))!.Auto);

        var (_, admin) = await NewStaffAsync(Roles.Admin);
        Assert.Null((await TourDataAsync(admin, "/Admin/Teachers"))!.Auto);
        Assert.Equal("admin", (await TourDataAsync(admin, "/Admin"))!.Auto);
    }

    [Fact]
    public async Task Completion_persists_across_sign_ins_and_is_per_user()
    {
        var (user, client) = await NewStaffAsync(Roles.Teacher);
        var (_, other) = await NewStaffAsync(Roles.Teacher);

        Assert.Equal(HttpStatusCode.NoContent, (await RecordAsync(client, "teacher", "completed")).StatusCode);
        Assert.Null((await TourDataAsync(client, "/Teacher"))!.Auto);

        // A fresh sign-in (as after logging out and in again) still knows.
        var again = await SignInAsync(_factory, user.UserName!);
        var data = await TourDataAsync(again, "/Teacher");
        Assert.Null(data!.Auto);
        Assert.Equal("completed", data.Root.GetProperty("tours")[0].GetProperty("status").GetString());

        // Another teacher is unaffected.
        Assert.Equal("teacher", (await TourDataAsync(other, "/Teacher"))!.Auto);

        var row = Assert.Single(await RowsAsync(user.Id));
        Assert.Equal(TourOutcomes.Completed, row.Outcome);
        Assert.Equal(TourCatalog.TeacherTour.Version, row.Version);
        Assert.NotNull(row.CompletedAt);
    }

    [Fact]
    public async Task Skipping_stops_the_auto_start_and_a_replay_can_complete_it()
    {
        var (user, client) = await NewStaffAsync(Roles.Admin);
        Assert.Equal(HttpStatusCode.NoContent, (await RecordAsync(client, "admin", "skipped")).StatusCode);
        Assert.Null((await TourDataAsync(client, "/Admin"))!.Auto);
        Assert.Equal(TourOutcomes.Skipped, Assert.Single(await RowsAsync(user.Id)).Outcome);

        await RecordAsync(client, "admin", "completed");
        var row = Assert.Single(await RowsAsync(user.Id));
        Assert.Equal(TourOutcomes.Completed, row.Outcome);
        Assert.Equal(1, row.TimesCompleted);
    }

    [Fact]
    public async Task Replays_never_duplicate_rows_or_downgrade_completion()
    {
        var (user, client) = await NewStaffAsync(Roles.Teacher);
        await RecordAsync(client, "teacher", "completed");
        var token = StudentFlow.ExtractToken(await (await client.GetAsync("/Help")).Content.ReadAsStringAsync());
        // Concurrent replays finishing at once.
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            client.PostAsync("/Help?handler=Record", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["tour"] = "teacher", ["outcome"] = "completed", ["__RequestVerificationToken"] = token
            }))));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        await RecordAsync(client, "teacher", "skipped");

        var row = Assert.Single(await RowsAsync(user.Id));
        Assert.Equal(TourOutcomes.Completed, row.Outcome);
        Assert.Equal(7, row.TimesCompleted);
    }

    [Fact]
    public async Task A_new_tour_version_is_offered_again()
    {
        var (user, client) = await NewStaffAsync(Roles.Teacher);
        await using (var db = _factory.CreateDbContext())
        {
            db.UserTourProgress.Add(new UserTourProgress
            {
                UserId = user.Id, TourKey = "teacher", Version = TourCatalog.TeacherTour.Version - 1,
                Outcome = TourOutcomes.Completed, CompletedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, TimesCompleted = 1
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal("teacher", (await TourDataAsync(client, "/Teacher"))!.Auto);
    }

    [Fact]
    public async Task Recording_is_limited_to_the_users_own_tours_and_validated()
    {
        var (user, teacher) = await NewStaffAsync(Roles.Teacher);
        Assert.Equal(HttpStatusCode.NotFound, (await RecordAsync(teacher, "admin", "completed")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RecordAsync(teacher, "superadmin", "completed")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RecordAsync(teacher, "nope", "completed")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RecordAsync(teacher, "teacher", "deleted")).StatusCode);

        var (_, admin) = await NewStaffAsync(Roles.Admin);
        Assert.Equal(HttpStatusCode.NotFound, (await RecordAsync(admin, "superadmin", "completed")).StatusCode);

        // Antiforgery is required.
        var noToken = await teacher.PostAsync("/Help?handler=Record", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["tour"] = "teacher", ["outcome"] = "completed" }));
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);

        Assert.Empty(await RowsAsync(user.Id));

        // Anonymous visitors can't reach Help, and public pages carry no tour.
        var anonymous = NewClient(_factory);
        Assert.True(IsSignInRedirect(await anonymous.GetAsync("/Help")));
        var home = await (await anonymous.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("ev-tour-data", home);
        Assert.DoesNotContain("tour.js", home);
    }

    [Fact]
    public async Task Every_step_points_at_a_real_page_and_element()
    {
        // The Super Admin sees every admin page; a teacher with an assessment link sees the full workspace.
        var super = await SignInSuperAdminAsync(_factory);
        var (teacherUser, teacher) = await NewStaffAsync(Roles.Teacher);
        var seeded = await _factory.SeedAssessmentAsync();
        await using (var db = _factory.CreateDbContext())
        {
            var testId = (await db.TeacherAssessments.SingleAsync(x => x.PublicId == seeded.PublicId)).TestId;
            db.TeacherAssessments.Add(new TeacherAssessment { TeacherId = teacherUser.Id, TestId = testId });
            await db.SaveChangesAsync();
        }

        foreach (var (tour, client) in new[] { (TourCatalog.AdminTour, super), (TourCatalog.SuperAdminTour, super), (TourCatalog.TeacherTour, teacher) })
        {
            var data = (await TourDataAsync(client, "/Help"))!;
            var steps = data.Root.GetProperty("tours").EnumerateArray().Single(t => t.GetProperty("key").GetString() == tour.Key).GetProperty("steps");
            Assert.Equal(tour.Steps.Count, steps.GetArrayLength());
            foreach (var step in steps.EnumerateArray())
            {
                var title = step.GetProperty("title").GetString();
                var url = step.GetProperty("url").ValueKind == JsonValueKind.Null ? "/Help" : step.GetProperty("url").GetString()!;
                var response = await client.GetAsync(url);
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{tour.Key}: '{title}' page {url} returned {(int)response.StatusCode}");
                var html = await response.Content.ReadAsStringAsync();
                var targets = step.GetProperty("targets").EnumerateArray().Select(x => x.GetString()!).ToList();
                if (targets.Count == 0) continue; // an information-only step
                var anchors = targets.Select(sel => Regex.Match(sel, "data-tour=\\\\?\"([a-z-]+)").Groups[1].Value).ToList();
                Assert.All(anchors, a => Assert.False(string.IsNullOrEmpty(a), $"{tour.Key}: '{title}' uses a selector other than [data-tour]"));
                // The preferred element is there (fallbacks are for empty or narrow pages).
                Assert.True(html.Contains($"data-tour=\"{anchors[0]}\""), $"{tour.Key}: '{title}' has no {anchors[0]} on {url}");
            }
        }
    }

    [Fact]
    public async Task Help_page_lists_the_users_tours_with_status()
    {
        var (_, teacher) = await NewStaffAsync(Roles.Teacher);
        var html = await (await teacher.GetAsync("/Help")).Content.ReadAsStringAsync();
        Assert.Contains("data-tour-card=\"teacher\"", html);
        Assert.DoesNotContain("data-tour-card=\"admin\"", html);
        Assert.Contains("Not taken yet", html);
        // The Help menu is in the header on every staff page.
        Assert.Contains("id=\"ev-help-menu\"", html);

        await RecordAsync(teacher, "teacher", "completed");
        html = await (await teacher.GetAsync("/Help")).Content.ReadAsStringAsync();
        Assert.Contains("data-tour-status=\"completed\"", html);

        var super = await SignInSuperAdminAsync(_factory);
        html = await (await super.GetAsync("/Help")).Content.ReadAsStringAsync();
        Assert.Contains("data-tour-card=\"admin\"", html);
        Assert.Contains("data-tour-card=\"superadmin\"", html);
    }
}
