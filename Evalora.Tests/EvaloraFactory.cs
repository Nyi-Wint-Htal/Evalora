using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Evalora.Tests;

// Starts the real application against a throw-away PostgreSQL database.
// Set EVALORA_TEST_POSTGRES to an admin connection string; the default
// matches the CI service container.
public class EvaloraFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly string AdminConnectionString =
        Environment.GetEnvironmentVariable("EVALORA_TEST_POSTGRES")
        ?? "Host=localhost;Username=postgres;Password=postgres;Database=postgres";

    private readonly string _databaseName = "evalora_test_" + Guid.NewGuid().ToString("N")[..12];

    public string ConnectionString { get; }

    public EvaloraFactory()
    {
        ConnectionString = new NpgsqlConnectionStringBuilder(AdminConnectionString)
        {
            Database = _databaseName,
            // Room for the concurrency tests.
            MaxPoolSize = 50
        }.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:EvaloraConnection", ConnectionString);
        builder.UseSetting("InitialAdmin:Email", "admin@example.test");
        builder.UseSetting("InitialAdmin:FullName", "Test Admin");
        builder.UseSetting("InitialAdmin:Password", "TestAdmin123");
        builder.UseSetting("Assessment:SubmissionGraceSeconds", "120");
        builder.UseSetting("RateLimiting:StudentStartPerMinute", "10000");
        builder.UseSetting("RateLimiting:LoginPerMinute", "10000");
        builder.UseSetting("RateLimiting:AccountPerMinute", "10000");
        builder.UseSetting("App:PublicUrl", "https://localhost");
    }

    public virtual async Task InitializeAsync()
    {
        await using (var admin = new NpgsqlConnection(AdminConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_databaseName}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        await using var context = CreateDbContext();
        await context.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (_dbServices != null) await _dbServices.DisposeAsync();
        NpgsqlConnection.ClearAllPools();

        await using var admin = new NpgsqlConnection(AdminConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand(
            $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    private ServiceProvider? _dbServices;

    // Identity shapes its part of the EF model from IdentityOptions, so the
    // context is built with the same Identity registration as the app.
    public EvaloraDbContext CreateDbContext()
    {
        _dbServices ??= BuildDbServices();
        return _dbServices.CreateScope().ServiceProvider.GetRequiredService<EvaloraDbContext>();
    }

    private ServiceProvider BuildDbServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<EvaloraDbContext>(options =>
            options.UseNpgsql(ConnectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", EvaloraDbContext.Schema)));
        services.AddDefaultIdentity<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<EvaloraDbContext>();
        return services.BuildServiceProvider();
    }

    // Every seeded link gets one active class of its teacher, so the student
    // helpers can start attempts (a class code is required).
    private static async Task<SeededAssessment> AddClassAsync(EvaloraDbContext context, TeacherAssessment link, string teacherId, string suffix)
    {
        var cls = new StudentClass
        {
            TeacherId = teacherId,
            Name = "Class " + suffix,
            Code = TestCode(), CodeDisplay = "",
            CreatedAt = DateTime.UtcNow,
            CodeChangedAt = DateTime.UtcNow
        };
        context.StudentClasses.Add(cls);
        await context.SaveChangesAsync();
        StudentFlow.ClassCodes[link.PublicId] = cls.Code;
        return new SeededAssessment(link.Id, link.PublicId, cls.Id, cls.Code);
    }

    /// <summary>A unique synthetic class code (the school's codes are entered by teachers in the app).</summary>
    public static string TestCode() => "T" + Guid.NewGuid().ToString("N")[..9].ToUpperInvariant();

    /// <summary>Gives a seeded link, and its class, to another teacher.</summary>
    public async Task MoveLinkToTeacherAsync(SeededAssessment link, string teacherId)
    {
        await using var db = CreateDbContext();
        var ta = await db.TeacherAssessments.SingleAsync(t => t.Id == link.TeacherAssessmentId);
        ta.TeacherId = teacherId;
        var cls = await db.StudentClasses.SingleAsync(c => c.Id == link.ClassId);
        cls.TeacherId = teacherId;
        await db.SaveChangesAsync();
    }

    public HttpClient CreateStudentClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost")
        });

    // Creates a published, timed (or untimed) assessment with one
    // multiple-choice question whose correct answer is "4", assigned to a
    // teacher. Returns the student link id.
    public async Task<SeededAssessment> SeedAssessmentAsync(int? timeLimitMinutes = 30)
    {
        await using var context = CreateDbContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var teacher = new ApplicationUser
        {
            UserName = $"teacher-{suffix}@example.test",
            NormalizedUserName = $"TEACHER-{suffix}@EXAMPLE.TEST",
            Email = $"teacher-{suffix}@example.test",
            NormalizedEmail = $"TEACHER-{suffix}@EXAMPLE.TEST",
            FullName = "Teacher",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        context.Users.Add(teacher);

        var subject = new Subject { Name = "Maths " + suffix };
        var level = new Level { Name = "Level " + suffix };
        context.AddRange(subject, level);
        await context.SaveChangesAsync();

        for (var i = 0; i < 2; i++)
        {
            var question = new Question
            {
                Text = $"What is 2 + 2? ({i})",
                QuestionType = "MultipleChoice",
                SubjectId = subject.Id,
                LevelId = level.Id,
                Options =
                {
                    new QuestionOption { Text = "3", DisplayOrder = 1 },
                    new QuestionOption { Text = "4", DisplayOrder = 2 }
                },
                AcceptedAnswers = { new QuestionAcceptedAnswer { AnswerText = "4" } }
            };
            context.Questions.Add(question);
        }

        var test = new Test
        {
            Title = "Arithmetic " + suffix,
            SubjectId = subject.Id,
            LevelId = level.Id,
            CreatedByUserId = teacher.Id,
            IsPublished = true,
            TimeLimitMinutes = timeLimitMinutes
        };
        context.Tests.Add(test);
        await context.SaveChangesAsync();

        var version = new TestVersion { TestId = test.Id, VersionNumber = 1, Title = test.Title };
        context.TestVersions.Add(version);
        await context.SaveChangesAsync();

        context.TestFormatRules.Add(new TestFormatRule
        {
            TestId = test.Id,
            TestVersionId = version.Id,
            QuestionType = "MultipleChoice",
            QuestionCount = 2,
            MarksPerQuestion = 1m
        });

        var teacherAssessment = new TeacherAssessment { TestId = test.Id, TeacherId = teacher.Id };
        context.TeacherAssessments.Add(teacherAssessment);
        await context.SaveChangesAsync();

        return await AddClassAsync(context, teacherAssessment, teacher.Id, suffix);
    }

    // One question of every supported format (1 mark each), so the exam
    // page can be exercised end to end. Correct answers: MC "4",
    // MS {"2","3"}, TF "True", fill "Paris", matching pairs as listed,
    // ordering items in the listed order.
    public async Task<SeededAssessment> SeedMixedAssessmentAsync(int? timeLimitMinutes = 30)
    {
        await using var context = CreateDbContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var teacher = new ApplicationUser
        {
            UserName = $"mixed-{suffix}@example.test",
            NormalizedUserName = $"MIXED-{suffix}@EXAMPLE.TEST",
            Email = $"mixed-{suffix}@example.test",
            NormalizedEmail = $"MIXED-{suffix}@EXAMPLE.TEST",
            FullName = "Mixed Teacher",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        context.Users.Add(teacher);
        var subject = new Subject { Name = "General " + suffix };
        var level = new Level { Name = "Level " + suffix };
        context.AddRange(subject, level);
        await context.SaveChangesAsync();

        Question Make(string type, string text) => new()
        {
            Text = text, QuestionType = type, SubjectId = subject.Id, LevelId = level.Id
        };

        var mc = Make("MultipleChoice", "What is 2 + 2?");
        mc.Options.Add(new QuestionOption { Text = "3", DisplayOrder = 1 });
        mc.Options.Add(new QuestionOption { Text = "4", DisplayOrder = 2 });
        mc.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "4" });

        var ms = Make("MultipleSelect", "Which numbers are prime?");
        foreach (var (o, i) in new[] { "1", "2", "3", "4" }.Select((o, i) => (o, i)))
            ms.Options.Add(new QuestionOption { Text = o, DisplayOrder = i + 1 });
        ms.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "2" });
        ms.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "3" });

        var tf = Make("TrueFalse", "The sun is a star.");
        tf.Options.Add(new QuestionOption { Text = "True", DisplayOrder = 1 });
        tf.Options.Add(new QuestionOption { Text = "False", DisplayOrder = 2 });
        tf.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "True" });

        var fill = Make("FillInTheBlank", "The capital of France is ___.");
        fill.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "Paris" });

        var match = Make("Matching", "Match each country to its capital.");
        match.ConfigurationJson = JsonSerializer.Serialize(new
        {
            pairs = new[] { new { left = "Japan", right = "Tokyo" }, new { left = "Thailand", right = "Bangkok" } }
        });

        var order = Make("SentenceOrdering", "Put the numbers in order.");
        order.ConfigurationJson = JsonSerializer.Serialize(new { items = new[] { "one", "two", "three" } });

        context.Questions.AddRange(mc, ms, tf, fill, match, order);

        var test = new Test
        {
            Title = "Mixed formats " + suffix,
            SubjectId = subject.Id,
            LevelId = level.Id,
            CreatedByUserId = teacher.Id,
            IsPublished = true,
            TimeLimitMinutes = timeLimitMinutes
        };
        context.Tests.Add(test);
        await context.SaveChangesAsync();

        var version = new TestVersion { TestId = test.Id, VersionNumber = 1, Title = test.Title };
        context.TestVersions.Add(version);
        await context.SaveChangesAsync();

        foreach (var type in new[] { "MultipleChoice", "MultipleSelect", "TrueFalse", "FillInTheBlank", "Matching", "SentenceOrdering" })
        {
            context.TestFormatRules.Add(new TestFormatRule
            {
                TestId = test.Id, TestVersionId = version.Id, QuestionType = type, QuestionCount = 1, MarksPerQuestion = 1m
            });
        }

        var teacherAssessment = new TeacherAssessment { TestId = test.Id, TeacherId = teacher.Id };
        context.TeacherAssessments.Add(teacherAssessment);
        await context.SaveChangesAsync();
        return await AddClassAsync(context, teacherAssessment, teacher.Id, suffix);
    }
}

public record SeededAssessment(int TeacherAssessmentId, Guid PublicId, int ClassId = 0, string ClassCode = "");

public record StartedAttempt(string TakeUrl, Guid AttemptPublicId, List<int> QuestionIds, string Token, string ResumeCode);

public static class StudentFlow
{
    /// <summary>Class code of each seeded link, sent by the helpers unless a test passes its own.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> ClassCodes = new();

    private static readonly Regex TokenRegex =
        new("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"", RegexOptions.Compiled);

    private static readonly Regex QuestionIdRegex =
        new("data-question-id=\"(\\d+)\"", RegexOptions.Compiled);

    private static readonly Regex ResumeCodeRegex =
        new("id=\"resumeCode\">([A-Z0-9]{4}-[A-Z0-9]{4})<", RegexOptions.Compiled);

    public static string ExtractToken(string html)
    {
        var match = TokenRegex.Match(html);
        Assert.True(match.Success, "Antiforgery token not found in page.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    public static async Task<HttpResponseMessage> PostStartAsync(
        HttpClient client, Guid publicId, string email, string? resumeCode = null, string? classCode = null)
    {
        var startUrl = $"/Assessments/Start/{publicId}";
        var page = await client.GetStringAsync(startUrl);

        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractToken(page),
            ["publicId"] = publicId.ToString(),
            ["Input.StudentName"] = "Student " + email,
            ["Input.StudentEmail"] = email,
            ["Input.ClassCode"] = classCode ?? ClassCodes.GetValueOrDefault(publicId, "")
        };

        if (resumeCode != null)
            fields["Input.ResumeCode"] = resumeCode;

        return await client.PostAsync(startUrl, new FormUrlEncodedContent(fields));
    }

    public static async Task<StartedAttempt> StartAsync(HttpClient client, Guid publicId, string email)
    {
        var response = await PostStartAsync(client, publicId, email);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var takeUrl = response.Headers.Location!.OriginalString;
        return await OpenTakeAsync(client, takeUrl);
    }

    public static async Task<StartedAttempt> OpenTakeAsync(HttpClient client, string takeUrl)
    {
        var html = await client.GetStringAsync(takeUrl);

        var ids = QuestionIdRegex.Matches(html).Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.NotEmpty(ids);

        var resume = ResumeCodeRegex.Match(html);
        Assert.True(resume.Success, "Resume code not shown on the Take page.");

        var attemptPublicId = Guid.Parse(takeUrl.TrimEnd('/').Split('/').Last());

        return new StartedAttempt(takeUrl, attemptPublicId, ids, ExtractToken(html), resume.Groups[1].Value);
    }

    public static FormUrlEncodedContent AnswerForm(
        StartedAttempt attempt, string answer, bool autoSubmit = false, bool consent = false)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = attempt.Token,
            ["AutoSubmit"] = autoSubmit ? "true" : "false",
            ["ScoreSharingConsent"] = consent ? "true" : "false"
        };

        foreach (var id in attempt.QuestionIds)
            fields[$"Answers[{id}]"] = JsonSerializer.Serialize(answer);

        return new FormUrlEncodedContent(fields);
    }

    public static Task<HttpResponseMessage> SaveAsync(HttpClient client, StartedAttempt attempt, string answer) =>
        client.PostAsync(attempt.TakeUrl + "?handler=SaveProgress", AnswerForm(attempt, answer));

    public static Task<HttpResponseMessage> SubmitAsync(
        HttpClient client, StartedAttempt attempt, string answer, bool autoSubmit = false) =>
        client.PostAsync(attempt.TakeUrl + "?handler=Submit", AnswerForm(attempt, answer, autoSubmit));
}
