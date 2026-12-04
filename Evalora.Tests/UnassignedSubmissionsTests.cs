using System.Net;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Tests;

/// <summary>Super Admin clean-up of attempts made without a class code (synthetic data; own database).</summary>
public class UnassignedSubmissionsTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public UnassignedSubmissionsTests(EvaloraFactory factory) => _factory = factory;

    private const string Url = "/Admin/Settings";

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, int expected, string word) =>
        TestStaff.PostFormAsync(client, Url, new() { ["expectedTotal"] = expected.ToString(), ["confirmWord"] = word },
            $"{Url}?handler=DeleteUnassigned");

    /// <summary>Two submitted attempts with a class, then two of them made "unassigned" plus one unfinished unassigned attempt.</summary>
    private async Task<(int Kept, List<int> Unassigned)> SeedAsync()
    {
        var link = await _factory.SeedAssessmentAsync();
        var kept = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);
        var a = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);
        var b = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);
        await using var db = _factory.CreateDbContext();
        await db.TestAttempts.Where(x => x.Id == a || x.Id == b).ExecuteUpdateAsync(u => u.SetProperty(x => x.StudentClassId, (int?)null));
        await db.TestAttempts.Where(x => x.Id == b).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsCompleted, false).SetProperty(x => x.SubmittedAt, (DateTime?)null));
        return (kept, new() { a, b });
    }

    private async Task<int> UnassignedLeftAsync()
    {
        await using var db = _factory.CreateDbContext();
        return await db.TestAttempts.CountAsync(a => a.StudentClassId == null);
    }

    [Fact]
    public async Task Super_admin_deletes_only_attempts_without_a_class_after_typing_the_confirmation()
    {
        var (kept, unassigned) = await SeedAsync();
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var total = await UnassignedLeftAsync();
        int unfinished;
        await using (var before = _factory.CreateDbContext())
            unfinished = await before.TestAttempts.CountAsync(a => a.StudentClassId == null && !a.IsCompleted);

        var page = await ClassSeed.PageTextAsync(await admin.GetAsync(Url));
        Assert.Contains("Submissions without a class", page);

        // Wrong word: nothing happens.
        await DeleteAsync(admin, total, "delete");
        Assert.Equal(total, await UnassignedLeftAsync());

        // Stale count (the page showed a different number): nothing happens.
        await DeleteAsync(admin, total + 1, "DELETE");
        Assert.Equal(total, await UnassignedLeftAsync());

        Assert.Equal(HttpStatusCode.Redirect, (await DeleteAsync(admin, total, "DELETE")).StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.TestAttempts.CountAsync(a => a.StudentClassId == null));
        Assert.False(await db.TestAttempts.AnyAsync(a => unassigned.Contains(a.Id)));
        Assert.False(await db.SubmissionAnswers.AnyAsync(x => unassigned.Contains(x.TestAttemptId)));
        Assert.False(await db.AttemptQuestions.AnyAsync(x => unassigned.Contains(x.TestAttemptId)));
        // The attempt with a class, its answers and questions are untouched.
        Assert.True(await db.TestAttempts.AnyAsync(a => a.Id == kept));
        Assert.True(await db.SubmissionAnswers.AnyAsync(x => x.TestAttemptId == kept));
        Assert.True(await db.AttemptQuestions.AnyAsync(x => x.TestAttemptId == kept));
        var log = await db.AdminActivities.SingleAsync(x => x.Action == "attempts.unassigned-deleted");
        Assert.Contains($"{total - unfinished} submitted and {unfinished} unfinished", log.Summary);

        Assert.DoesNotContain("Submissions without a class", await ClassSeed.PageTextAsync(await admin.GetAsync(Url)));
    }

    [Fact]
    public async Task Admins_and_teachers_cannot_delete_them()
    {
        await SeedAsync();
        var total = await UnassignedLeftAsync();
        var admin = await TestStaff.CreateAsync(_factory, "Plain Admin", Roles.Admin);
        var teacher = await TestStaff.CreateAsync(_factory, "Plain Teacher", Roles.Teacher);
        foreach (var user in new[] { admin, teacher })
        {
            var client = await TestStaff.SignInAsync(_factory, user.UserName!);
            Assert.True(TestStaff.IsAccessDenied(await client.GetAsync(Url)));
            // A token from a page they can open, posted to the Super Admin handler.
            var home = user == admin ? "/Admin/Teaching/Schedule" : "/Teacher/Classes";
            var post = await TestStaff.PostFormAsync(client, home, new() { ["expectedTotal"] = total.ToString(), ["confirmWord"] = "DELETE" },
                $"{Url}?handler=DeleteUnassigned");
            Assert.True(TestStaff.IsAccessDenied(post), $"{user.FullName}: {(int)post.StatusCode}");
        }
        Assert.Equal(total, await UnassignedLeftAsync());
    }
}
