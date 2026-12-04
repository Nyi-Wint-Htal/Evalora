using System.Net;
using System.Text;
using Evalora.Models;
using Evalora.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Class codes: helpers shared by the class tests (synthetic data only).</summary>
public static class ClassSeed
{
    public static async Task<string> TeacherOfAsync(EvaloraFactory factory, SeededAssessment link)
    {
        await using var db = factory.CreateDbContext();
        return await db.TeacherAssessments.Where(t => t.Id == link.TeacherAssessmentId).Select(t => t.TeacherId).SingleAsync();
    }

    public static async Task<StudentClass> AddClassAsync(EvaloraFactory factory, string teacherId, string? name = null,
        bool active = true, int? levelId = null, string? code = null)
    {
        await using var db = factory.CreateDbContext();
        var cls = new StudentClass
        {
            TeacherId = teacherId,
            Name = name ?? "Class " + Guid.NewGuid().ToString("N")[..8],
            Code = StudentClassService.Normalize(code) ?? EvaloraFactory.TestCode(),
            CodeDisplay = code ?? "",
            IsActive = active,
            LevelId = levelId,
            CreatedAt = DateTime.UtcNow,
            CodeChangedAt = DateTime.UtcNow
        };
        db.StudentClasses.Add(cls);
        await db.SaveChangesAsync();
        return cls;
    }

    /// <summary>Starts and submits on <paramref name="link"/> with <paramref name="classCode"/>; returns the attempt id.</summary>
    public static async Task<int> SubmitWithCodeAsync(EvaloraFactory factory, SeededAssessment link, string classCode, string answer = "4")
    {
        var student = factory.CreateStudentClient();
        var email = $"student-{Guid.NewGuid():N}@example.test";
        var start = await PostStartAsync(student, link.PublicId, email, classCode: classCode);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var attempt = await OpenTakeAsync(student, start.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.Redirect, (await SubmitAsync(student, attempt, answer)).StatusCode);
        await using var db = factory.CreateDbContext();
        return await db.TestAttempts.Where(a => a.AttemptPublicId == attempt.AttemptPublicId).Select(a => a.Id).SingleAsync();
    }

    public static async Task<string> PageTextAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
}

public class ClassCodeStudentTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassCodeStudentTests(EvaloraFactory factory) => _factory = factory;

    private async Task<int> AttemptCountAsync(SeededAssessment link)
    {
        await using var db = _factory.CreateDbContext();
        return await db.TestAttempts.CountAsync(a => a.TeacherAssessmentId == link.TeacherAssessmentId);
    }

    private async Task AssertRejectedAsync(SeededAssessment link, string? code, string message)
    {
        var before = await AttemptCountAsync(link);
        var response = await PostStartAsync(_factory.CreateStudentClient(), link.PublicId, $"s-{Guid.NewGuid():N}@example.test", classCode: code ?? "");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(message, await ClassSeed.PageTextAsync(response));
        Assert.Equal(before, await AttemptCountAsync(link));
    }

    [Fact]
    public async Task Valid_code_starts_an_attempt_in_that_class()
    {
        var link = await _factory.SeedAssessmentAsync();
        var id = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(link.ClassId, (await db.TestAttempts.SingleAsync(a => a.Id == id)).StudentClassId);
    }

    [Theory]
    [InlineData("lower")]
    [InlineData("dashed")]
    [InlineData("spaced")]
    public async Task Code_is_accepted_in_lower_case_and_with_a_dash_or_spaces(string form)
    {
        var link = await _factory.SeedAssessmentAsync();
        var code = form switch
        {
            "lower" => link.ClassCode.ToLowerInvariant(),
            "dashed" => $"{link.ClassCode[..4]}-{link.ClassCode[4..]}",
            _ => $" {link.ClassCode[..4]} {link.ClassCode[4..]} "
        };
        var id = await ClassSeed.SubmitWithCodeAsync(_factory, link, code);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(link.ClassId, (await db.TestAttempts.SingleAsync(a => a.Id == id)).StudentClassId);
    }

    [Fact]
    public async Task Missing_code_is_refused()
    {
        var link = await _factory.SeedAssessmentAsync();
        await AssertRejectedAsync(link, "", StudentClassService.Message(StudentClassService.Problem.Missing));
    }

    [Fact]
    public async Task Unknown_and_other_teachers_codes_get_the_same_generic_error()
    {
        var link = await _factory.SeedAssessmentAsync();
        var other = await _factory.SeedAssessmentAsync();
        var generic = StudentClassService.Message(StudentClassService.Problem.NotFound);
        await AssertRejectedAsync(link, "ZZZZ-ZZZZ", generic);
        await AssertRejectedAsync(link, "not a code", generic);
        // A real, active code of another teacher must not reveal that it exists.
        await AssertRejectedAsync(link, other.ClassCode, generic);
    }

    [Fact]
    public async Task Two_teachers_can_use_the_same_school_code_and_each_link_finds_its_own_class()
    {
        var first = await _factory.SeedAssessmentAsync();
        var second = await _factory.SeedAssessmentAsync();
        var a = await ClassSeed.AddClassAsync(_factory, await ClassSeed.TeacherOfAsync(_factory, first), "M.3/1 Maths", code: "M.3/1");
        var b = await ClassSeed.AddClassAsync(_factory, await ClassSeed.TeacherOfAsync(_factory, second), "M.3/1 English", code: "M.3/1");

        var x = await ClassSeed.SubmitWithCodeAsync(_factory, first, "m3-1");
        var y = await ClassSeed.SubmitWithCodeAsync(_factory, second, "M 3 1");

        await using var db = _factory.CreateDbContext();
        Assert.Equal(a.Id, (await db.TestAttempts.SingleAsync(t => t.Id == x)).StudentClassId);
        Assert.Equal(b.Id, (await db.TestAttempts.SingleAsync(t => t.Id == y)).StudentClassId);
    }

    [Fact]
    public async Task Deactivated_code_is_refused_for_new_attempts()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        var inactive = await ClassSeed.AddClassAsync(_factory, teacher, active: false);
        await AssertRejectedAsync(link, inactive.Code, StudentClassService.Message(StudentClassService.Problem.Inactive));
    }

    [Fact]
    public async Task Class_of_another_level_is_refused()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        int otherLevel;
        await using (var db = _factory.CreateDbContext())
        {
            var level = new Level { Name = "Other level " + Guid.NewGuid().ToString("N")[..8] };
            db.Levels.Add(level);
            await db.SaveChangesAsync();
            otherLevel = level.Id;
        }
        var cls = await ClassSeed.AddClassAsync(_factory, teacher, levelId: otherLevel);
        await AssertRejectedAsync(link, cls.Code, StudentClassService.Message(StudentClassService.Problem.NotForThisAssessment));
    }

    [Fact]
    public async Task Class_with_the_assessments_level_is_accepted()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        int levelId;
        await using (var db = _factory.CreateDbContext())
            levelId = await db.TeacherAssessments.Where(t => t.Id == link.TeacherAssessmentId).Select(t => t.Test.LevelId).SingleAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, teacher, levelId: levelId);
        var id = await ClassSeed.SubmitWithCodeAsync(_factory, link, cls.Code);
        await using var check = _factory.CreateDbContext();
        Assert.Equal(cls.Id, (await check.TestAttempts.SingleAsync(a => a.Id == id)).StudentClassId);
    }

    [Fact]
    public async Task Same_link_serves_several_classes_and_each_attempt_keeps_its_own_class()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        var second = await ClassSeed.AddClassAsync(_factory, teacher, "Second class");

        var a = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);
        var b = await ClassSeed.SubmitWithCodeAsync(_factory, link, second.Code);

        await using var db = _factory.CreateDbContext();
        var rows = await db.TestAttempts.Where(x => x.Id == a || x.Id == b).ToDictionaryAsync(x => x.Id, x => x.StudentClassId);
        Assert.Equal(link.ClassId, rows[a]);
        Assert.Equal(second.Id, rows[b]);
    }

    [Fact]
    public async Task Student_cannot_choose_a_class_by_id()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        var other = await ClassSeed.AddClassAsync(_factory, teacher);
        var client = _factory.CreateStudentClient();
        var url = $"/Assessments/Start/{link.PublicId}";
        var page = await client.GetStringAsync(url);
        var response = await client.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractToken(page),
            ["publicId"] = link.PublicId.ToString(),
            ["Input.StudentName"] = "Student",
            ["Input.StudentEmail"] = $"s-{Guid.NewGuid():N}@example.test",
            ["Input.ClassCode"] = link.ClassCode,
            // Extra fields a student might add: ignored.
            ["Input.StudentClassId"] = other.Id.ToString(),
            ["StudentClassId"] = other.Id.ToString(),
            ["classId"] = other.Id.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var attemptId = Guid.Parse(response.Headers.Location!.OriginalString.TrimEnd('/').Split('/').Last());
        await using var db = _factory.CreateDbContext();
        Assert.Equal(link.ClassId, (await db.TestAttempts.SingleAsync(a => a.AttemptPublicId == attemptId)).StudentClassId);
    }

    [Fact]
    public async Task Resuming_on_another_device_needs_the_class_code_the_attempt_started_with()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        var other = await ClassSeed.AddClassAsync(_factory, teacher);
        var email = $"s-{Guid.NewGuid():N}@example.test";
        var started = await StartAsync(_factory.CreateStudentClient(), link.PublicId, email);

        var wrong = await PostStartAsync(_factory.CreateStudentClient(), link.PublicId, email, started.ResumeCode, other.Code);
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains(StudentClassService.Message(StudentClassService.Problem.DoesNotMatchAttempt), await ClassSeed.PageTextAsync(wrong));

        var right = await PostStartAsync(_factory.CreateStudentClient(), link.PublicId, email, started.ResumeCode, link.ClassCode);
        Assert.Equal(HttpStatusCode.Redirect, right.StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(link.ClassId, (await db.TestAttempts.SingleAsync(a => a.AttemptPublicId == started.AttemptPublicId)).StudentClassId);
    }
}

public class ClassCodeGenerationTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassCodeGenerationTests(EvaloraFactory factory) => _factory = factory;

    [Fact]
    public async Task Database_refuses_the_same_code_twice_for_one_teacher_but_not_across_teachers()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await ClassSeed.TeacherOfAsync(_factory, link);
        var other = await ClassSeed.TeacherOfAsync(_factory, await _factory.SeedAssessmentAsync());
        StudentClass Copy(string t, string name) => new()
        {
            TeacherId = t, Name = name, Code = link.ClassCode, CodeDisplay = link.ClassCode, IsActive = true,
            CreatedAt = DateTime.UtcNow, CodeChangedAt = DateTime.UtcNow
        };
        await using (var db = _factory.CreateDbContext())
        {
            db.StudentClasses.Add(Copy(teacher, "Copy"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = _factory.CreateDbContext())
        {
            db.StudentClasses.Add(Copy(other, "Same code, other teacher"));
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Service_refuses_a_duplicate_code_for_the_same_teacher()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Dup Teacher", Roles.Teacher);
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<StudentClassService>();
        Assert.True((await service.CreateAsync(teacher.Id, "First", null, "ENG-301")).Ok);
        var dup = await service.CreateAsync(teacher.Id, "Second", null, "eng 301");
        Assert.False(dup.Ok);
        Assert.Equal(StudentClassService.FieldCode, dup.Field);
    }

    [Theory]
    [InlineData("M.3/1", "M31")]
    [InlineData(" eng-301 ", "ENG301")]
    [InlineData("P 6 / 2", "P62")]
    [InlineData("ม.3/1", "ม31")]
    [InlineData("AB", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_ignores_case_spaces_and_punctuation(string? input, string? expected) =>
        Assert.Equal(expected, StudentClassService.Normalize(input));

    [Theory]
    [InlineData("M.3/1", null)]
    [InlineData("ENG_301 A", null)]
    [InlineData("", "Enter the class code")]
    [InlineData("A-1", "at least 3")]
    [InlineData("M3<1>", "letters, numbers, spaces")]
    [InlineData("=SUM(A1)", "letters, numbers, spaces")]
    public void Teacher_codes_are_validated(string input, string? problem)
    {
        var result = StudentClassService.CodeProblem(input);
        if (problem is null) Assert.Null(result);
        else Assert.Contains(problem, result);
    }
}

public class ClassManagementTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassManagementTests(EvaloraFactory factory) => _factory = factory;

    private const string ClassesUrl = "/Teacher/Classes";

    private async Task<(ApplicationUser Teacher, HttpClient Client)> TeacherAsync()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Class Teacher", Roles.Teacher);
        return (teacher, await TestStaff.SignInAsync(_factory, teacher.UserName!));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string handler, Dictionary<string, string>? fields = null, int? id = null) =>
        TestStaff.PostFormAsync(client, ClassesUrl, fields ?? new(), $"{ClassesUrl}?handler={handler}" + (id is null ? "" : $"&id={id}"));

    private async Task<StudentClass> ReloadAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.StudentClasses.AsNoTracking().SingleAsync(c => c.Id == id);
    }

    [Fact]
    public async Task Teacher_creates_a_class_with_a_code_and_sees_it_listed()
    {
        var (teacher, client) = await TeacherAsync();
        var response = await PostAsync(client, "Create", new() { ["Name"] = "Year 7 Blue", ["Code"] = "Y7-Blue" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        await using var db = _factory.CreateDbContext();
        var cls = await db.StudentClasses.SingleAsync(c => c.TeacherId == teacher.Id);
        Assert.Equal("Year 7 Blue", cls.Name);
        Assert.True(cls.IsActive);
        Assert.Equal("Y7BLUE", cls.Code);
        Assert.Equal("Y7-Blue", cls.CodeDisplay);

        var page = await client.GetStringAsync(ClassesUrl);
        Assert.Contains("Year 7 Blue", page);
        Assert.Contains("Y7-Blue", page);
        Assert.Contains("data-copy=", page);
    }

    [Fact]
    public async Task Duplicate_or_blank_names_are_refused()
    {
        var (teacher, client) = await TeacherAsync();
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Create", new() { ["Name"] = "Maths A", ["Code"] = "MA-1" })).StatusCode);
        var dup = await PostAsync(client, "Create", new() { ["Name"] = " maths a ", ["Code"] = "MA-2" });
        Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
        Assert.Contains("You already have a class with this name.", await ClassSeed.PageTextAsync(dup));
        var blank = await PostAsync(client, "Create", new() { ["Name"] = "  ", ["Code"] = "MA-3" });
        Assert.Contains("Enter a class name.", await ClassSeed.PageTextAsync(blank));
        var noCode = await PostAsync(client, "Create", new() { ["Name"] = "Maths B" });
        Assert.Contains("Enter the class code your school uses", await ClassSeed.PageTextAsync(noCode));
        var dupCode = await PostAsync(client, "Create", new() { ["Name"] = "Maths C", ["Code"] = "ma 1" });
        Assert.Contains("You already use this class code", await ClassSeed.PageTextAsync(dupCode));
        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.StudentClasses.CountAsync(c => c.TeacherId == teacher.Id));
    }

    [Fact]
    public async Task Different_teachers_may_use_the_same_class_name()
    {
        var (_, a) = await TeacherAsync();
        var (_, b) = await TeacherAsync();
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(a, "Create", new() { ["Name"] = "Shared name", ["Code"] = "SH-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(b, "Create", new() { ["Name"] = "Shared name", ["Code"] = "SH-1" })).StatusCode);
    }

    [Fact]
    public async Task Teacher_renames_deactivates_and_reactivates_a_class()
    {
        var (teacher, client) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Old name");

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Update", new() { ["Name"] = "New name", ["Code"] = cls.Code }, cls.Id)).StatusCode);
        Assert.Equal("New name", (await ReloadAsync(cls.Id)).Name);

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Deactivate", id: cls.Id)).StatusCode);
        Assert.False((await ReloadAsync(cls.Id)).IsActive);

        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Activate", id: cls.Id)).StatusCode);
        Assert.True((await ReloadAsync(cls.Id)).IsActive);
        Assert.Equal(cls.Code, (await ReloadAsync(cls.Id)).Code);
    }

    [Fact]
    public async Task Teacher_cannot_view_or_change_another_teachers_class()
    {
        var (owner, ownerClient) = await TeacherAsync();
        var (_, intruder) = await TeacherAsync();
        var cls = await ClassSeed.AddClassAsync(_factory, owner.Id, "Private class");

        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"{ClassesUrl}/{cls.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"{ClassesUrl}/{cls.Id}?handler=Csv")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(intruder, "Update", new() { ["Name"] = "Hijacked", ["Code"] = "HIJACK" }, cls.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(intruder, "Deactivate", id: cls.Id)).StatusCode);

        var after = await ReloadAsync(cls.Id);
        Assert.Equal("Private class", after.Name);
        Assert.True(after.IsActive);
        Assert.Equal(cls.Code, after.Code);
        Assert.DoesNotContain("Private class", await intruder.GetStringAsync(ClassesUrl));
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.GetAsync($"{ClassesUrl}/{cls.Id}")).StatusCode);
    }

    [Fact]
    public async Task Class_pages_need_the_teacher_role()
    {
        var admin = await TestStaff.CreateAsync(_factory, "Plain Admin", Roles.Admin);
        var client = await TestStaff.SignInAsync(_factory, admin.UserName!);
        Assert.True(TestStaff.IsAccessDenied(await client.GetAsync(ClassesUrl)));
        Assert.True(TestStaff.IsSignInRedirect(await TestStaff.NewClient(_factory).GetAsync(ClassesUrl)));
    }

    [Fact]
    public async Task Changing_the_code_replaces_it_but_keeps_past_submissions_in_the_class()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await TestStaff.CreateAsync(_factory, "Regen Teacher", Roles.Teacher);
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var before = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);

        var name = (await ReloadAsync(link.ClassId)).Name;
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(client, "Update", new() { ["Name"] = name, ["Code"] = "NEW-CODE-9" }, link.ClassId)).StatusCode);
        var fresh = await ReloadAsync(link.ClassId);
        Assert.Equal("NEWCODE9", fresh.Code);
        Assert.Equal("NEW-CODE-9", fresh.CodeDisplay);

        // The old code no longer starts attempts; the new one does, in the same class.
        var old = await PostStartAsync(_factory.CreateStudentClient(), link.PublicId, $"s-{Guid.NewGuid():N}@example.test", classCode: link.ClassCode);
        Assert.Equal(HttpStatusCode.OK, old.StatusCode);
        var after = await ClassSeed.SubmitWithCodeAsync(_factory, link, "new code 9");

        await using var db = _factory.CreateDbContext();
        var classes = await db.TestAttempts.Where(a => a.Id == before || a.Id == after).Select(a => a.StudentClassId).ToListAsync();
        Assert.All(classes, c => Assert.Equal(link.ClassId, c));
    }

    [Fact]
    public async Task Deactivating_keeps_past_submissions_in_the_class()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await TestStaff.CreateAsync(_factory, "Deact Teacher", Roles.Teacher);
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var id = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode);

        await PostAsync(client, "Deactivate", id: link.ClassId);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(link.ClassId, (await db.TestAttempts.SingleAsync(a => a.Id == id)).StudentClassId);
        var details = await client.GetStringAsync($"{ClassesUrl}/{link.ClassId}");
        Assert.Contains("Deactivated", details);
        Assert.Contains($"/Teacher/AttemptReview/{id}", details);
    }

    [Fact]
    public async Task Class_page_lists_its_submissions_and_exports_them()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await TestStaff.CreateAsync(_factory, "Details Teacher", Roles.Teacher);
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var other = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Other class");
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var mine = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode, "4");
        var theirs = await ClassSeed.SubmitWithCodeAsync(_factory, link, other.Code, "3");

        var page = await client.GetStringAsync($"{ClassesUrl}/{link.ClassId}");
        Assert.Contains($"/Teacher/AttemptReview/{mine}", page);
        Assert.DoesNotContain($"/Teacher/AttemptReview/{theirs}", page);

        var csv = await client.GetAsync($"{ClassesUrl}/{link.ClassId}?handler=Csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var lines = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync()).TrimStart('﻿').Trim().Split("\r\n");
        Assert.Equal(2, lines.Length); // header + 1 row
        Assert.Contains("Class", lines[0]);
        Assert.Contains("100", lines[1]);
    }
}

public class ClassResultsTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public ClassResultsTests(EvaloraFactory factory) => _factory = factory;

    /// <summary>One link with: class A (2 × 100%), class B (1 × 0%), and one legacy attempt without a class (100%).</summary>
    private async Task<(ApplicationUser Teacher, SeededAssessment Link, StudentClass B, int[] A, int BAttempt, int Legacy)> SeedAsync()
    {
        var link = await _factory.SeedAssessmentAsync();
        var teacher = await TestStaff.CreateAsync(_factory, "Results Teacher", Roles.Teacher);
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var b = await ClassSeed.AddClassAsync(_factory, teacher.Id, "Class B");
        var a1 = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode, "4");
        var a2 = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode, "4");
        var b1 = await ClassSeed.SubmitWithCodeAsync(_factory, link, b.Code, "3");
        var legacy = await ClassSeed.SubmitWithCodeAsync(_factory, link, link.ClassCode, "4");
        await using (var db = _factory.CreateDbContext())
        {
            // An attempt from before class codes existed.
            await db.TestAttempts.Where(x => x.Id == legacy).ExecuteUpdateAsync(s => s.SetProperty(x => x.StudentClassId, (int?)null));
        }
        return (teacher, link, b, [a1, a2], b1, legacy);
    }

    private static string Review(int id) => $"/Teacher/AttemptReview/{id}";

    private static async Task<string[]> CsvLinesAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('﻿').Trim().Split("\r\n");
    }

    [Fact]
    public async Task Teacher_results_show_all_classes_with_class_names_and_per_class_statistics()
    {
        var s = await SeedAsync();
        var client = await TestStaff.SignInAsync(_factory, s.Teacher.UserName!);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/Teacher/Results/{s.Link.TeacherAssessmentId}"));

        foreach (var id in s.A.Append(s.BAttempt).Append(s.Legacy)) Assert.Contains(Review(id), page);
        Assert.Contains("Class B", page);
        Assert.Contains("Unassigned", page);
        Assert.Contains("By class", page);
        Assert.Contains("All classes", page);
    }

    [Fact]
    public async Task Teacher_results_filter_by_class_and_by_unassigned()
    {
        var s = await SeedAsync();
        var client = await TestStaff.SignInAsync(_factory, s.Teacher.UserName!);
        var url = $"/Teacher/Results/{s.Link.TeacherAssessmentId}";

        var onlyB = await client.GetStringAsync($"{url}?class={s.B.Id}");
        Assert.Contains(Review(s.BAttempt), onlyB);
        Assert.All(s.A.Append(s.Legacy), id => Assert.DoesNotContain(Review(id), onlyB));

        var onlyA = await client.GetStringAsync($"{url}?class={s.Link.ClassId}");
        Assert.All(s.A, id => Assert.Contains(Review(id), onlyA));
        Assert.DoesNotContain(Review(s.BAttempt), onlyA);
        Assert.Contains("100%", onlyA); // class A average

        var legacy = await client.GetStringAsync($"{url}?class={ClassResults.Unassigned}");
        Assert.Contains(Review(s.Legacy), legacy);
        Assert.All(s.A.Append(s.BAttempt), id => Assert.DoesNotContain(Review(id), legacy));
    }

    [Fact]
    public async Task Filter_with_another_teachers_class_shows_nothing_extra()
    {
        var s = await SeedAsync();
        var other = await _factory.SeedAssessmentAsync();
        var client = await TestStaff.SignInAsync(_factory, s.Teacher.UserName!);
        var page = await client.GetStringAsync($"/Teacher/Results/{s.Link.TeacherAssessmentId}?class={other.ClassId}");
        // Ignored: the page falls back to all of this link's submissions.
        foreach (var id in s.A.Append(s.BAttempt).Append(s.Legacy)) Assert.Contains(Review(id), page);
        Assert.DoesNotContain("Class " + other.ClassCode, page);
    }

    [Fact]
    public async Task Teacher_csv_respects_the_class_filter()
    {
        var s = await SeedAsync();
        var client = await TestStaff.SignInAsync(_factory, s.Teacher.UserName!);
        var url = $"/Teacher/Results/{s.Link.TeacherAssessmentId}?handler=Csv";

        var all = await CsvLinesAsync(await client.GetAsync(url));
        Assert.Equal(1 + 4, all.Length);
        Assert.Contains(all, l => l.Contains(ClassResults.UnassignedLabel));

        var b = await CsvLinesAsync(await client.GetAsync($"{url}&class={s.B.Id}"));
        Assert.Equal(2, b.Length);
        Assert.Contains("Class B", b[1]);

        var none = await CsvLinesAsync(await client.GetAsync($"{url}&class={ClassResults.Unassigned}"));
        Assert.Equal(2, none.Length);
        Assert.Contains(ClassResults.UnassignedLabel, none[1]);
    }

    [Fact]
    public async Task Another_teacher_cannot_export_this_links_results()
    {
        var s = await SeedAsync();
        var intruder = await TestStaff.CreateAsync(_factory, "Other Teacher", Roles.Teacher);
        var client = await TestStaff.SignInAsync(_factory, intruder.UserName!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Teacher/Results/{s.Link.TeacherAssessmentId}?handler=Csv")).StatusCode);
    }

    [Fact]
    public async Task Admin_sees_every_class_and_can_filter_and_export()
    {
        var s = await SeedAsync();
        int testId;
        await using (var db = _factory.CreateDbContext())
            testId = await db.TeacherAssessments.Where(t => t.Id == s.Link.TeacherAssessmentId).Select(t => t.TestId).SingleAsync();
        var admin = await TestStaff.CreateAsync(_factory, "Results Admin", Roles.Admin);
        var client = await TestStaff.SignInAsync(_factory, admin.UserName!);
        var url = $"/Admin/Tests/Results?id={testId}";

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(url));
        Assert.Contains("Class B · Results Teacher", page);
        Assert.Contains("Unassigned", page);
        foreach (var id in s.A.Append(s.BAttempt).Append(s.Legacy)) Assert.Contains(Review(id), page);

        var onlyB = await client.GetStringAsync($"{url}&class={s.B.Id}");
        Assert.Contains(Review(s.BAttempt), onlyB);
        Assert.DoesNotContain(Review(s.A[0]), onlyB);

        var csv = await CsvLinesAsync(await client.GetAsync($"/Admin/Tests/Results?id={testId}&handler=Csv&class={s.Link.ClassId}"));
        Assert.Equal(1 + 2, csv.Length);
    }

    [Fact]
    public void Statistics_are_computed_per_group()
    {
        ClassResults.Row R(int id, int? cls, decimal score) =>
            new(id, "S", "s@example.test", cls, cls is null ? null : $"C{cls}", null, score, 2m, DateTime.UtcNow, false);
        var groups = ClassResults.Group([R(1, 1, 2), R(2, 1, 1), R(3, 2, 0), R(4, null, 2)]);
        Assert.Equal(["1", "2", ClassResults.Unassigned], groups.Select(g => g.Key));
        var c1 = groups[0].Stats;
        Assert.Equal(2, c1.Count);
        Assert.Equal(75m, c1.Average);
        Assert.Equal(75m, c1.Median);
        Assert.Equal(100m, c1.Highest);
        Assert.Equal(50m, c1.Lowest);
        Assert.True(groups[^1].IsUnassigned);
    }

    [Fact]
    public void Csv_neutralises_formulas_in_student_text()
    {
        var row = new ClassResults.Row(1, "=HYPERLINK(\"x\")", "s@example.test", null, null, null, 1, 2, DateTime.UtcNow, false);
        var text = Encoding.UTF8.GetString(ClassResults.ToCsv([row], includeAssessment: false));
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", text);
    }
}
