using System.Net;
using Evalora.Models;
using Evalora.Ui;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Tests;

/// <summary>Questions with more options and accepted answers than the form starts with (synthetic data only).</summary>
public class QuestionRowsTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public QuestionRowsTests(EvaloraFactory factory) => _factory = factory;

    private async Task<(int Subject, int Level)> LookupsAsync()
    {
        await _factory.SeedAssessmentAsync(); // makes sure an active subject and level exist
        await using var db = _factory.CreateDbContext();
        return (await db.Subjects.Where(s => s.IsActive).Select(s => s.Id).FirstAsync(),
                await db.Levels.Where(l => l.IsActive).Select(l => l.Id).FirstAsync());
    }

    private async Task<Question> PostAsync(Dictionary<string, string> fields, string text)
    {
        var (subject, level) = await LookupsAsync();
        fields["Input.SubjectId"] = subject.ToString();
        fields["Input.LevelId"] = level.ToString();
        fields["Input.Text"] = text;
        fields["Input.IsActive"] = "true";
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var response = await TestStaff.PostFormAsync(admin, "/Admin/Questions/Create", fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        return await db.Questions.Include(q => q.Options).Include(q => q.AcceptedAnswers).SingleAsync(q => q.Text == text);
    }

    [Fact]
    public async Task Multiple_select_can_have_more_than_four_options()
    {
        var fields = new Dictionary<string, string> { ["Input.QuestionType"] = "MultipleSelect" };
        for (var i = 0; i < 7; i++) fields[$"Input.OptionTexts[{i}]"] = $"Choice {i + 1}";
        fields["Input.CorrectOptionIndices"] = "5"; // FormUrlEncodedContent can't repeat keys; one correct option is enough here
        var q = await PostAsync(fields, "Seven options " + EvaloraFactory.TestCode());

        Assert.Equal(7, q.Options.Count);
        Assert.Equal(Enumerable.Range(1, 7), q.Options.OrderBy(o => o.DisplayOrder).Select(o => o.DisplayOrder));
        Assert.Equal("Choice 6", Assert.Single(q.AcceptedAnswers).AnswerText);
    }

    [Fact]
    public async Task Multiple_choice_correct_answer_follows_the_option_position_beyond_d()
    {
        var fields = new Dictionary<string, string> { ["Input.QuestionType"] = "MultipleChoice", ["Input.CorrectOptionIndex"] = "4" };
        for (var i = 0; i < 6; i++) fields[$"Input.OptionTexts[{i}]"] = $"Answer {QuestionLetters.Of(i)}";
        var q = await PostAsync(fields, "Six options " + EvaloraFactory.TestCode());
        Assert.Equal(6, q.Options.Count);
        Assert.Equal("Answer E", Assert.Single(q.AcceptedAnswers).AnswerText);
    }

    [Fact]
    public async Task Fill_in_the_blank_can_have_more_than_three_accepted_answers()
    {
        var fields = new Dictionary<string, string> { ["Input.QuestionType"] = "FillInTheBlank" };
        for (var i = 0; i < 5; i++) fields[$"Input.AcceptedAnswers[{i}]"] = $"answer{i}";
        var q = await PostAsync(fields, "Five answers ___ " + EvaloraFactory.TestCode());
        Assert.Equal(5, q.AcceptedAnswers.Count);
    }

    [Fact]
    public async Task The_form_offers_add_buttons_for_every_list()
    {
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var page = await admin.GetStringAsync("/Admin/Questions/Create");
        foreach (var target in new[] { "#optionRows", "#answerRows", "#matchingRows", "#orderingRows" })
            Assert.Contains($"data-add-row=\"{target}\"", page);
        Assert.Contains("aria-label=\"Remove option A\"", page);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(3, "D")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    [InlineData(51, "AZ")]
    [InlineData(52, "BA")]
    public void Option_letters_continue_after_z(int index, string letter) => Assert.Equal(letter, QuestionLetters.Of(index));
}
