using System.Net;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Admin results by teacher and class, the admin Classes pages, the compact teacher class list
/// and the retired score-sharing consent (synthetic data only).</summary>
public class ClassResultsAdminTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassResultsAdminTests(EvaloraFactory factory) => _factory = factory;

    private static string Review(int id) => $"/Teacher/AttemptReview/{id}";

    /// <summary>Teacher 1 has a class with two submissions; teacher 2 has a link to the same test and a class without submissions.</summary>
    private async Task<(int TestId, ApplicationUser T1, ApplicationUser T2, SeededAssessment Link, StudentClass Empty, int[] Attempts)> SeedAsync()
    {
        var tag = EvaloraFactory.TestCode();
        var link = await _factory.SeedAssessmentAsync();
        var t1 = await TestStaff.CreateAsync(_factory, "Filter One " + tag, Roles.Teacher);
        var t2 = await TestStaff.CreateAsync(_factory, "Filter Two " + tag, Roles.Teacher);
        await _factory.MoveLinkToTeacherAsync(link, t1.Id);
        var a1 = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode, "4");
        var a2 = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode, "3");
        var empty = await ClassSeed.AddClassAsync(_factory, t2.Id, "Quiet class " + tag);
        int testId;
        await using (var db = _factory.CreateDbContext())
        {
            testId = await db.TeacherAssessments.Where(t => t.Id == link.TeacherAssessmentId).Select(t => t.TestId).SingleAsync();
            db.TeacherAssessments.Add(new TeacherAssessment { TestId = testId, TeacherId = t2.Id });
            await db.SaveChangesAsync();
        }
        return (testId, t1, t2, link, empty, [a1, a2]);
    }

    private async Task<HttpClient> AdminAsync() =>
        await TestStaff.SignInAsync(_factory, (await TestStaff.CreateAsync(_factory, "Class Admin " + EvaloraFactory.TestCode(), Roles.Admin)).UserName!);

    [Fact]
    public async Task Admin_results_filter_by_teacher_and_list_classes_without_submissions()
    {
        var s = await SeedAsync();
        var admin = await AdminAsync();
        var url = $"/Admin/Tests/Results?id={s.TestId}";

        var all = WebUtility.HtmlDecode(await admin.GetStringAsync(url));
        Assert.Contains($"value=\"{s.T1.Id}\"", all);
        Assert.Contains($"value=\"{s.T2.Id}\"", all);
        Assert.Contains($"{s.Empty.Name} · {s.T2.FullName}", all); // class without submissions is listed
        Assert.All(s.Attempts, id => Assert.Contains(Review(id), all));

        var two = WebUtility.HtmlDecode(await admin.GetStringAsync($"{url}&teacher={s.T2.Id}"));
        Assert.All(s.Attempts, id => Assert.DoesNotContain(Review(id), two));
        Assert.Contains($"{s.Empty.Name} · {s.T2.FullName}", two);
        Assert.DoesNotContain($"value=\"{s.Link.ClassId}\"", two); // teacher 1's class isn't offered

        var one = await admin.GetStringAsync($"{url}&teacher={s.T1.Id}");
        Assert.All(s.Attempts, id => Assert.Contains(Review(id), one));

        // A class of another teacher is ignored rather than showing nothing.
        var mismatch = await admin.GetStringAsync($"{url}&teacher={s.T2.Id}&class={s.Link.ClassId}");
        Assert.DoesNotContain(Review(s.Attempts[0]), mismatch);

        var csv = await admin.GetAsync($"{url}&handler=Csv&teacher={s.T1.Id}");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var lines = (await csv.Content.ReadAsStringAsync()).TrimStart('﻿').Trim().Split("\r\n");
        Assert.Equal(3, lines.Length);
        Assert.DoesNotContain("sharing", lines[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Admin_classes_list_and_class_results_across_assessments()
    {
        var s = await SeedAsync();
        var admin = await AdminAsync();

        var list = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Classes?teacher={s.T1.Id}"));
        Assert.Contains($"/Admin/Classes/{s.Link.ClassId}", list);
        Assert.DoesNotContain($"/Admin/Classes/{s.Empty.Id}", list);
        Assert.Contains("data-tour=\"admin-classes\"", list);

        var search = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Classes?q={Uri.EscapeDataString(s.Empty.Name)}"));
        Assert.Contains($"/Admin/Classes/{s.Empty.Id}", search);
        Assert.DoesNotContain($"/Admin/Classes/{s.Link.ClassId}", search);

        var details = await admin.GetStringAsync($"/Admin/Classes/{s.Link.ClassId}");
        Assert.All(s.Attempts, id => Assert.Contains(Review(id), details));
        Assert.Contains($"/Admin/Tests/Results?id={s.TestId}", WebUtility.HtmlDecode(details));

        var csv = await admin.GetAsync($"/Admin/Classes/{s.Link.ClassId}?handler=Csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/Admin/Classes/999999")).StatusCode);
    }

    [Fact]
    public async Task Teachers_cannot_open_the_admin_class_pages()
    {
        var s = await SeedAsync();
        var teacher = await TestStaff.SignInAsync(_factory, s.T1.UserName!);
        Assert.True(TestStaff.IsAccessDenied(await teacher.GetAsync("/Admin/Classes")));
        Assert.True(TestStaff.IsAccessDenied(await teacher.GetAsync($"/Admin/Classes/{s.Link.ClassId}")));
    }

    [Fact]
    public async Task Teacher_class_list_is_compact_with_search_and_folded_deactivated_classes()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Many Classes " + EvaloraFactory.TestCode(), Roles.Teacher);
        for (var i = 0; i < 5; i++) await ClassSeed.AddClassAsync(_factory, teacher.Id, $"Group {i}");
        var off = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Old group", active: false);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);

        var page = await client.GetStringAsync("/Teacher/Classes");
        Assert.Contains("data-class-search", page);
        Assert.Contains("data-class-inactive", page);
        Assert.Contains($"aria-controls=\"manage-{off.Id}\"", page);
        Assert.Contains("data-tour=\"classes-list\"", page);
        // The manage panel holds the edit form, closed until opened.
        Assert.Matches($"id=\"manage-{off.Id}\"[^>]*hidden", page);
    }

    [Fact]
    public async Task Students_are_not_asked_for_score_sharing_consent()
    {
        var link = await _factory.SeedAssessmentAsync();
        var student = _factory.CreateStudentClient();
        var started = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        var take = await student.GetStringAsync(started.TakeUrl);
        Assert.DoesNotContain("ScoreSharingConsent", take);
        Assert.DoesNotContain("shared publicly", take);

        // Even a posted consent value is ignored.
        var form = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = started.Token, ["AutoSubmit"] = "false", ["ScoreSharingConsent"] = "true"
        };
        foreach (var id in started.QuestionIds) form[$"Answers[{id}]"] = "\"4\"";
        var response = await student.PostAsync(started.TakeUrl + "?handler=Submit", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        var attempt = await db.TestAttempts.SingleAsync(a => a.AttemptPublicId == started.AttemptPublicId);
        Assert.True(attempt.IsCompleted);
        Assert.False(attempt.ScoreSharingConsent);
    }
}
