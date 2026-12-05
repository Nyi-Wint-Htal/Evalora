using System.Net;
using System.Text.Json;
using Evalora.Models;
using Evalora.Services;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Tests;

/// <summary>Matching questions with extra answers that match no item (synthetic data only).</summary>
public class MatchingExtrasTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public MatchingExtrasTests(EvaloraFactory factory) => _factory = factory;

    private async Task<Dictionary<string, string>> MatchingFormAsync(string text, params string[] extras)
    {
        await _factory.SeedAssessmentAsync(); // makes sure an active subject and level exist
        await using var db = _factory.CreateDbContext();
        var fields = new Dictionary<string, string>
        {
            ["Input.SubjectId"] = (await db.Subjects.Where(s => s.IsActive).Select(s => s.Id).FirstAsync()).ToString(),
            ["Input.LevelId"] = (await db.Levels.Where(l => l.IsActive).Select(l => l.Id).FirstAsync()).ToString(),
            ["Input.Text"] = text,
            ["Input.IsActive"] = "true",
            ["Input.QuestionType"] = "Matching",
            ["Input.MatchingLeftItems[0]"] = "Cat", ["Input.MatchingRightItems[0]"] = "Meow",
            ["Input.MatchingLeftItems[1]"] = "Dog", ["Input.MatchingRightItems[1]"] = "Woof",
        };
        for (var i = 0; i < extras.Length; i++) fields[$"Input.MatchingExtraItems[{i}]"] = extras[i];
        return fields;
    }

    private async Task<Question?> FindAsync(string text)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Questions.AsNoTracking().SingleOrDefaultAsync(q => q.Text == text);
    }

    [Fact]
    public async Task Extra_answers_are_saved_and_shown_again_when_editing()
    {
        var text = "Animal sounds " + EvaloraFactory.TestCode();
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var created = await TestStaff.PostFormAsync(admin, "/Admin/Questions/Create", await MatchingFormAsync(text, " Moo ", "", "Quack"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        var q = await FindAsync(text);
        Assert.NotNull(q);
        Assert.Equal(["Moo", "Quack"], MatchingExtras.Read(q!.ConfigurationJson));
        using (var doc = JsonDocument.Parse(q.ConfigurationJson!))
            Assert.Equal(2, doc.RootElement.GetProperty("pairs").GetArrayLength());

        var edit = await admin.GetStringAsync($"/Admin/Questions/Edit/{q.Id}");
        Assert.Contains("value=\"Moo\"", edit);
        Assert.Contains("value=\"Quack\"", edit);

        // Removing all extras on edit stores none.
        var fields = await MatchingFormAsync(text);
        fields["Input.Id"] = q.Id.ToString();
        var saved = await TestStaff.PostFormAsync(admin, $"/Admin/Questions/Edit/{q.Id}", fields);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Empty(MatchingExtras.Read((await FindAsync(text))!.ConfigurationJson));
    }

    [Fact]
    public async Task An_extra_answer_cannot_repeat_a_real_answer_or_another_extra()
    {
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var clash = "Clash " + EvaloraFactory.TestCode();
        var response = await TestStaff.PostFormAsync(admin, "/Admin/Questions/Create", await MatchingFormAsync(clash, "woof"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("already a matching answer", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        Assert.Null(await FindAsync(clash));

        var twice = "Twice " + EvaloraFactory.TestCode();
        response = await TestStaff.PostFormAsync(admin, "/Admin/Questions/Create", await MatchingFormAsync(twice, "Moo", "moo"));
        Assert.Contains("Extra answers must be unique", await response.Content.ReadAsStringAsync());
        Assert.Null(await FindAsync(twice));
    }

    private static AttemptQuestion Snapshot() => new()
    {
        QuestionType = "Matching",
        Marks = 2m,
        AnswerKeyJson = JsonSerializer.Serialize(new
        {
            acceptedAnswers = Array.Empty<string>(),
            configurationJson = JsonSerializer.Serialize(new
            {
                pairs = new[] { new { left = "Cat", right = "Meow" }, new { left = "Dog", right = "Woof" } },
                extras = new[] { "Moo" }
            })
        })
    };

    [Fact]
    public void Choosing_an_extra_answer_is_wrong_and_the_real_pairs_are_still_right()
    {
        var right = AnswerGrader.GradeAnswer(Snapshot(), JsonSerializer.Serialize(new { pairs = new Dictionary<string, string> { ["Cat"] = "Meow", ["Dog"] = "Woof" } }));
        Assert.True(right.IsCorrect);
        Assert.Equal(2m, right.AwardedMarks);

        var decoy = AnswerGrader.GradeAnswer(Snapshot(), JsonSerializer.Serialize(new { pairs = new Dictionary<string, string> { ["Cat"] = "Moo", ["Dog"] = "Woof" } }));
        Assert.False(decoy.IsCorrect);
    }

    [Fact]
    public async Task Students_are_told_when_some_answers_are_not_used()
    {
        var link = await _factory.SeedAssessmentAsync();
        var student = _factory.CreateStudentClient();
        var started = await StudentFlow.StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        await using (var db = _factory.CreateDbContext())
        {
            var id = started.QuestionIds[0];
            await db.AttemptQuestions.Where(q => q.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(q => q.QuestionType, "Matching")
                .SetProperty(q => q.QuestionDataJson, "{\"leftItems\":[\"Cat\",\"Dog\"],\"rightItems\":[\"Woof\",\"Moo\",\"Meow\"]}"));
        }
        var page = await student.GetStringAsync(started.TakeUrl);
        Assert.Contains("Some answers are not used.", page);
        Assert.Contains(">Moo</option>", page);
    }

    [Fact]
    public void Older_questions_without_extras_read_as_none()
    {
        Assert.Empty(MatchingExtras.Read("{\"pairs\":[]}"));
        Assert.Empty(MatchingExtras.Read((string?)null));
    }
}
