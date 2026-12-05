using System.Net;
using System.Text.Json;
using Evalora.Models;
using Evalora.Services;
using Evalora.Ui;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Safe question deletion, long question text and short answer questions (synthetic data only).</summary>
public class QuestionDeleteAndShortAnswerTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public QuestionDeleteAndShortAnswerTests(EvaloraFactory factory) => _factory = factory;

    private async Task<(int SubjectId, int LevelId, int TestId)> AssessmentOfAsync(SeededAssessment link)
    {
        await using var db = _factory.CreateDbContext();
        var test = await db.TeacherAssessments.Where(t => t.Id == link.TeacherAssessmentId).Select(t => t.Test).SingleAsync();
        return (test.SubjectId, test.LevelId, test.Id);
    }

    private async Task<int> AddQuestionAsync(int subjectId, int levelId, string type = "MultipleChoice", bool active = true, string? config = null, string? text = null)
    {
        await using var db = _factory.CreateDbContext();
        var q = new Question
        {
            Text = text ?? "Question " + EvaloraFactory.TestCode(),
            QuestionType = type,
            SubjectId = subjectId,
            LevelId = levelId,
            IsActive = active,
            ConfigurationJson = config
        };
        if (type == "MultipleChoice")
        {
            q.Options.Add(new QuestionOption { Text = "3", DisplayOrder = 1 });
            q.Options.Add(new QuestionOption { Text = "4", DisplayOrder = 2 });
            q.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "4" });
        }
        db.Questions.Add(q);
        await db.SaveChangesAsync();
        return q.Id;
    }

    private async Task<HttpResponseMessage> DeleteFromListAsync(HttpClient client, int id) =>
        await TestStaff.PostFormAsync(client, "/Admin/Questions", new Dictionary<string, string>(), $"/Admin/Questions?handler=Delete&id={id}");

    private async Task<bool> ExistsAsync(int id)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Questions.AnyAsync(q => q.Id == id);
    }

    // ---------- Safe delete ----------

    [Fact]
    public async Task An_unused_question_is_deleted_with_its_options_and_answers_and_the_action_is_logged()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, _) = await AssessmentOfAsync(link);
        var id = await AddQuestionAsync(subjectId, levelId);

        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var response = await DeleteFromListAsync(admin, id);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Questions.AnyAsync(q => q.Id == id));
        Assert.False(await db.QuestionOptions.AnyAsync(o => o.QuestionId == id));
        Assert.False(await db.QuestionAcceptedAnswers.AnyAsync(a => a.QuestionId == id));
        Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "question.deleted" && a.TargetId == id.ToString()));
    }

    [Fact]
    public async Task A_question_a_published_assessment_still_needs_is_kept()
    {
        // The seeded assessment draws 2 multiple choice questions and the bank has exactly 2.
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, _) = await AssessmentOfAsync(link);
        int id;
        await using (var db = _factory.CreateDbContext())
            id = await db.Questions.Where(q => q.SubjectId == subjectId && q.LevelId == levelId).Select(q => q.Id).FirstAsync();

        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        await DeleteFromListAsync(admin, id);
        Assert.True(await ExistsAsync(id));

        var edit = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Questions/Edit/{id}"));
        Assert.Contains("too few active questions", edit);
        Assert.DoesNotContain("handler=Delete", edit);

        // Once there's a spare question, it can go, and students can still start.
        await AddQuestionAsync(subjectId, levelId);
        await DeleteFromListAsync(admin, id);
        Assert.False(await ExistsAsync(id));
        var started = await StartAsync(_factory.CreateStudentClient(), link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        Assert.Equal(2, started.QuestionIds.Count);
    }

    [Fact]
    public async Task An_inactive_question_and_a_question_linked_to_an_assessment()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, testId) = await AssessmentOfAsync(link);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        // Inactive questions are never drawn, so they can always be deleted.
        var inactive = await AddQuestionAsync(subjectId, levelId, active: false);
        await DeleteFromListAsync(admin, inactive);
        Assert.False(await ExistsAsync(inactive));

        var linked = await AddQuestionAsync(subjectId, levelId, active: false);
        await using (var db = _factory.CreateDbContext())
        {
            db.TestQuestions.Add(new TestQuestion { TestId = testId, QuestionId = linked });
            await db.SaveChangesAsync();
        }
        var response = await TestStaff.PostFormAsync(admin, $"/Admin/Questions/Edit/{linked}", new Dictionary<string, string>(), $"/Admin/Questions/Edit/{linked}?handler=Delete");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(await ExistsAsync(linked));
    }

    [Fact]
    public async Task Past_attempts_keep_their_copy_of_a_deleted_question()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, _) = await AssessmentOfAsync(link);
        await AddQuestionAsync(subjectId, levelId); // a spare, so deleting one is allowed
        var started = await StartAsync(_factory.CreateStudentClient(), link.PublicId, $"student-{Guid.NewGuid():N}@example.test");

        int sourceId;
        string text;
        await using (var db = _factory.CreateDbContext())
        {
            var aq = await db.AttemptQuestions.SingleAsync(q => q.Id == started.QuestionIds[0]);
            sourceId = aq.SourceQuestionId!.Value;
            text = aq.QuestionText;
        }

        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        await DeleteFromListAsync(admin, sourceId);
        Assert.False(await ExistsAsync(sourceId));

        await using var check = _factory.CreateDbContext();
        Assert.Equal(text, (await check.AttemptQuestions.SingleAsync(q => q.Id == started.QuestionIds[0])).QuestionText);
    }

    [Fact]
    public async Task Teachers_cannot_delete_questions()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, _) = await AssessmentOfAsync(link);
        var id = await AddQuestionAsync(subjectId, levelId, active: false);

        var teacher = await TestStaff.CreateAsync(_factory, "Delete Teacher", Roles.Teacher);
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var page = await client.GetAsync("/Teacher");
        var token = ExtractToken(await page.Content.ReadAsStringAsync());
        var response = await client.PostAsync($"/Admin/Questions?handler=Delete&id={id}",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.True(TestStaff.IsAccessDenied(response), $"Expected access denied, got {response.StatusCode}");
        Assert.True(await ExistsAsync(id));
    }

    // ---------- Long question text ----------

    [Fact]
    public void A_passage_is_split_from_the_question_by_a_blank_line()
    {
        var layout = QuestionTextLayout.Of("First paragraph.\r\nStill first.\r\n\r\n  Second paragraph.  \n\n\nWhat is the main idea?");
        Assert.Equal(["First paragraph.\nStill first.", "Second paragraph."], layout.Passage);
        Assert.Equal("What is the main idea?", layout.Prompt);
        Assert.True(layout.IsLong);

        var shortOne = QuestionTextLayout.Of("What is 2 + 2?");
        Assert.Empty(shortOne.Passage);
        Assert.False(shortOne.IsLong);
        Assert.True(QuestionTextLayout.Of(new string('a', QuestionTextLayout.LongLength + 1)).IsLong);
    }

    [Fact]
    public async Task Students_see_the_passage_in_a_reading_box_above_the_question()
    {
        var link = await _factory.SeedAssessmentAsync();
        var student = _factory.CreateStudentClient();
        var again = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        await using (var db = _factory.CreateDbContext())
        {
            var id = again.QuestionIds[0];
            await db.AttemptQuestions.Where(q => q.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(q => q.QuestionText, "The fox ran.\nIt was fast.\n\nWhy did the fox run?"));
        }
        var page = WebUtility.HtmlDecode(await student.GetStringAsync(again.TakeUrl));
        Assert.Contains("class=\"ev-passage\"", page);
        Assert.Contains("<p>The fox ran.\nIt was fast.</p>", page);
        Assert.Matches("<h2 class=\"ev-q-text is-long\" id=\"q-\\d+-text\" tabindex=\"-1\">Why did the fox run\\?</h2>", page);
    }

    [Fact]
    public async Task Question_text_longer_than_the_limit_is_refused()
    {
        await _factory.SeedAssessmentAsync();
        await using var db = _factory.CreateDbContext();
        var fields = new Dictionary<string, string>
        {
            ["Input.SubjectId"] = (await db.Subjects.Where(s => s.IsActive).Select(s => s.Id).FirstAsync()).ToString(),
            ["Input.LevelId"] = (await db.Levels.Where(l => l.IsActive).Select(l => l.Id).FirstAsync()).ToString(),
            ["Input.Text"] = new string('x', QuestionTextLayout.MaxLength + 1),
            ["Input.IsActive"] = "true",
            ["Input.QuestionType"] = "ShortAnswer",
        };
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var response = await TestStaff.PostFormAsync(admin, "/Admin/Questions/Create", fields);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Question text can be up to", await response.Content.ReadAsStringAsync());
    }

    // ---------- Short answer ----------

    [Fact]
    public async Task A_short_answer_question_is_saved_with_its_marking_guide()
    {
        await _factory.SeedAssessmentAsync();
        var text = "Explain photosynthesis " + EvaloraFactory.TestCode();
        await using var db = _factory.CreateDbContext();
        var fields = new Dictionary<string, string>
        {
            ["Input.SubjectId"] = (await db.Subjects.Where(s => s.IsActive).Select(s => s.Id).FirstAsync()).ToString(),
            ["Input.LevelId"] = (await db.Levels.Where(l => l.IsActive).Select(l => l.Id).FirstAsync()).ToString(),
            ["Input.Text"] = text,
            ["Input.IsActive"] = "true",
            ["Input.QuestionType"] = "ShortAnswer",
            ["Input.ShortAnswerGuide"] = "  Mentions sunlight, water and carbon dioxide.  ",
        };
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var created = await TestStaff.PostFormAsync(admin, "/Admin/Questions/Create", fields);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        var q = await db.Questions.AsNoTracking().SingleAsync(x => x.Text == text);
        Assert.Equal("ShortAnswer", q.QuestionType);
        Assert.Equal("Mentions sunlight, water and carbon dioxide.", ShortAnswer.ReadGuide(q.ConfigurationJson));
        Assert.False(await db.QuestionAcceptedAnswers.AnyAsync(a => a.QuestionId == q.Id));

        var edit = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Questions/Edit/{q.Id}"));
        Assert.Contains("Mentions sunlight, water and carbon dioxide.</textarea>", edit);
    }

    [Fact]
    public void Short_answers_are_never_marked_automatically()
    {
        var question = new AttemptQuestion
        {
            QuestionType = "ShortAnswer",
            Marks = 2m,
            AnswerKeyJson = JsonSerializer.Serialize(new { acceptedAnswers = Array.Empty<string>(), configurationJson = ShortAnswer.Configuration("anything") })
        };
        Assert.Equal((false, 0m), AnswerGrader.GradeAnswer(question, JsonSerializer.Serialize("anything")));
    }

    [Fact]
    public async Task Students_write_a_short_answer_and_the_teacher_marks_it()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Short Answer Teacher", Roles.Teacher);
        var link = await _factory.SeedAssessmentAsync();
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var (subjectId, levelId, testId) = await AssessmentOfAsync(link);
        const string guide = "GUIDE-mentions-the-water-cycle";
        await AddQuestionAsync(subjectId, levelId, "ShortAnswer", config: ShortAnswer.Configuration(guide), text: "Describe the water cycle.");
        await using (var db = _factory.CreateDbContext())
        {
            var versionId = await db.TestVersions.Where(v => v.TestId == testId).Select(v => v.Id).SingleAsync();
            db.TestFormatRules.Add(new TestFormatRule { TestId = testId, TestVersionId = versionId, QuestionType = "ShortAnswer", QuestionCount = 1, MarksPerQuestion = 3m });
            await db.SaveChangesAsync();
        }

        var student = _factory.CreateStudentClient();
        var started = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        var take = await student.GetStringAsync(started.TakeUrl);
        Assert.Contains("long-text-answer", take);
        Assert.DoesNotContain(guide, take); // the guide is for teachers only

        int shortId;
        await using (var db = _factory.CreateDbContext())
            shortId = await db.AttemptQuestions.Where(q => started.QuestionIds.Contains(q.Id) && q.QuestionType == "ShortAnswer").Select(q => q.Id).SingleAsync();
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = started.Token,
            ["AutoSubmit"] = "false",
            [$"Answers[{shortId}]"] = JsonSerializer.Serialize("Water evaporates,\nforms clouds and falls as rain.")
        };
        foreach (var id in started.QuestionIds.Where(id => id != shortId)) fields[$"Answers[{id}]"] = JsonSerializer.Serialize("4");
        var submitted = await student.PostAsync(started.TakeUrl + "?handler=Submit", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);

        int attemptId, answerId;
        await using (var db = _factory.CreateDbContext())
        {
            var attempt = await db.TestAttempts.Include(a => a.Answers).SingleAsync(a => a.AttemptPublicId == started.AttemptPublicId);
            attemptId = attempt.Id;
            var answer = attempt.Answers.Single(a => a.AttemptQuestionId == shortId);
            answerId = answer.Id;
            Assert.Equal(0m, answer.AwardedMarks);
            Assert.Equal(2m, attempt.Score);
            Assert.Equal(5m, attempt.MaxScore);
        }

        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var results = await client.GetStringAsync($"/Teacher/Results/{link.TeacherAssessmentId}");
        Assert.Contains("1 to mark", results);

        var review = WebUtility.HtmlDecode(await client.GetStringAsync(ReviewSeed.ReviewUrl(attemptId)));
        Assert.Contains("Needs marking", review);
        Assert.Contains(guide, review);
        Assert.Contains("1 short answer still needs marking", review);
        Assert.Contains("Water evaporates,\nforms clouds and falls as rain.", review);

        var graded = await ReviewSeed.GradeAsync(client, attemptId, answerId, "correct", "2.5");
        Assert.Equal(HttpStatusCode.Redirect, graded.StatusCode);
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(4.5m, (await db.TestAttempts.SingleAsync(a => a.Id == attemptId)).Score);

        review = WebUtility.HtmlDecode(await client.GetStringAsync(ReviewSeed.ReviewUrl(attemptId)));
        Assert.DoesNotContain("Needs marking", review);
        Assert.DoesNotContain("still needs marking", review);
        Assert.DoesNotContain("1 to mark", await client.GetStringAsync($"/Teacher/Results/{link.TeacherAssessmentId}"));
    }
}
