using System.Net;
using System.Text.Json;
using Evalora.Models;
using Evalora.Services;
using Evalora.Ui;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.StudentFlow;

namespace Evalora.Tests;

/// <summary>Shared reading passages: bank, editor, drawing, exam and review (synthetic data only).</summary>
public class PassageTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public PassageTests(EvaloraFactory factory) => _factory = factory;

    private async Task<(int SubjectId, int LevelId, int TestId)> AssessmentOfAsync(SeededAssessment link)
    {
        await using var db = _factory.CreateDbContext();
        var test = await db.TeacherAssessments.Where(t => t.Id == link.TeacherAssessmentId).Select(t => t.Test).SingleAsync();
        return (test.SubjectId, test.LevelId, test.Id);
    }

    /// <summary>A passage with <paramref name="questions"/> multiple choice questions (orders reversed vs ids).</summary>
    private async Task<(int PassageId, List<int> QuestionIds)> AddPassageAsync(int subjectId, int levelId, int questions, string? title = "River floods", string? text = null)
    {
        await using var db = _factory.CreateDbContext();
        var passage = new Passage
        {
            Title = title,
            Text = text ?? "PASSAGE-" + EvaloraFactory.TestCode() + "\n\nThe second paragraph of the passage.",
            SubjectId = subjectId,
            LevelId = levelId,
            IsActive = true
        };
        for (var i = 0; i < questions; i++)
        {
            var q = new Question
            {
                Text = $"Passage question order {questions - i}",
                QuestionType = "MultipleChoice",
                SubjectId = subjectId,
                LevelId = levelId,
                IsActive = true,
                PassageOrder = questions - i
            };
            q.Options.Add(new QuestionOption { Text = "3", DisplayOrder = 1 });
            q.Options.Add(new QuestionOption { Text = "4", DisplayOrder = 2 });
            q.AcceptedAnswers.Add(new QuestionAcceptedAnswer { AnswerText = "4" });
            passage.Questions.Add(q);
        }
        db.Passages.Add(passage);
        await db.SaveChangesAsync();
        return (passage.Id, passage.Questions.OrderBy(q => q.PassageOrder).Select(q => q.Id).ToList());
    }

    private async Task AddPassageRuleAsync(int testId, int count, decimal marks = 1m)
    {
        await using var db = _factory.CreateDbContext();
        var versionId = await db.TestVersions.Where(v => v.TestId == testId).Select(v => v.Id).SingleAsync();
        db.TestFormatRules.Add(new TestFormatRule { TestId = testId, TestVersionId = versionId, QuestionType = QuestionDraw.PassageRule, QuestionCount = count, MarksPerQuestion = marks });
        await db.SaveChangesAsync();
    }

    [Fact]
    public void Passage_ranges_group_neighbouring_questions()
    {
        var ranges = SharedPassageView.Ranges([null, 7, 7, 7, null, 9, 9]);
        Assert.Null(ranges[0]);
        Assert.Equal((2, 4), ranges[1]);
        Assert.Equal((2, 4), ranges[3]);
        Assert.Null(ranges[4]);
        Assert.Equal((6, 7), ranges[6]);
        Assert.Equal("questions 2–4", new SharedPassageView(null, "x", "id", 2, 4).Range);
    }

    [Fact]
    public async Task A_student_gets_a_whole_passage_group_in_order_and_passage_questions_are_not_drawn_as_standalone()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, testId) = await AssessmentOfAsync(link);
        var (passageId, ordered) = await AddPassageAsync(subjectId, levelId, 3);
        await AddPassageRuleAsync(testId, 1, 2m);

        // The multiple choice rule (2) must never pick the passage's multiple choice questions.
        for (var run = 0; run < 3; run++)
        {
            var student = _factory.CreateStudentClient();
            var started = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
            Assert.Equal(5, started.QuestionIds.Count);

            await using var db = _factory.CreateDbContext();
            var snapshot = await db.AttemptQuestions.Where(q => started.QuestionIds.Contains(q.Id)).OrderBy(q => q.SortOrder).ToListAsync();
            Assert.All(snapshot.Take(2), q => Assert.Null(q.PassageGroup));
            Assert.DoesNotContain(snapshot.Take(2), q => ordered.Contains(q.SourceQuestionId!.Value));
            Assert.Equal(ordered, snapshot.Skip(2).Select(q => q.SourceQuestionId!.Value).ToList());
            Assert.All(snapshot.Skip(2), q =>
            {
                Assert.Equal(passageId, q.PassageGroup);
                Assert.Equal("River floods", q.PassageTitle);
                Assert.StartsWith("PASSAGE-", q.PassageText);
                Assert.Equal(2m, q.Marks);
            });

            if (run == 0)
            {
                var take = WebUtility.HtmlDecode(await student.GetStringAsync(started.TakeUrl));
                Assert.Contains("Read “River floods”, then answer questions 3–5.", take);
                Assert.Equal(2, CountOf(take, "Show “River floods”"));
                Assert.Equal(3, CountOf(take, "The second paragraph of the passage."));
            }
        }
    }

    [Fact]
    public async Task The_teacher_review_shows_the_passage_with_each_question()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Passage Teacher", Roles.Teacher);
        var link = await _factory.SeedAssessmentAsync();
        await _factory.MoveLinkToTeacherAsync(link, teacher.Id);
        var (subjectId, levelId, testId) = await AssessmentOfAsync(link);
        await AddPassageAsync(subjectId, levelId, 2, title: null);
        await AddPassageRuleAsync(testId, 1);

        var student = _factory.CreateStudentClient();
        var started = await StartAsync(student, link.PublicId, $"student-{Guid.NewGuid():N}@example.test");
        var fields = new Dictionary<string, string> { ["__RequestVerificationToken"] = started.Token, ["AutoSubmit"] = "false" };
        foreach (var id in started.QuestionIds) fields[$"Answers[{id}]"] = JsonSerializer.Serialize("4");
        Assert.Equal(HttpStatusCode.Redirect, (await student.PostAsync(started.TakeUrl + "?handler=Submit", new FormUrlEncodedContent(fields))).StatusCode);

        int attemptId;
        await using (var db = _factory.CreateDbContext())
            attemptId = await db.TestAttempts.Where(a => a.AttemptPublicId == started.AttemptPublicId).Select(a => a.Id).SingleAsync();
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);
        var review = WebUtility.HtmlDecode(await client.GetStringAsync(ReviewSeed.ReviewUrl(attemptId)));
        Assert.Equal(2, CountOf(review, "Show the passage"));
        Assert.Contains("(for questions 3–4)", review);
    }

    [Fact]
    public async Task Configure_and_review_count_usable_passages_and_publishing_needs_enough()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, testId) = await AssessmentOfAsync(link);
        await AddPassageAsync(subjectId, levelId, 2);
        await AddPassageAsync(subjectId, levelId, 4);
        // An inactive passage and a passage without active questions are not usable.
        var (inactiveId, _) = await AddPassageAsync(subjectId, levelId, 1);
        var (emptyId, emptyQs) = await AddPassageAsync(subjectId, levelId, 1);
        await using (var db = _factory.CreateDbContext())
        {
            (await db.Passages.FindAsync(inactiveId))!.IsActive = false;
            (await db.Questions.FindAsync(emptyQs[0]))!.IsActive = false;
            await db.SaveChangesAsync();
        }

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var draw = scope.ServiceProvider.GetRequiredService<QuestionDraw>();
            var stats = await draw.PassageStatsAsync(subjectId, levelId);
            Assert.Equal(2, stats.Count);
            Assert.Equal([2, 4], stats.Sizes);
            var rules = new List<TestFormatRule>
            {
                new() { QuestionType = "MultipleChoice", QuestionCount = 2, MarksPerQuestion = 1m },
                new() { QuestionType = QuestionDraw.PassageRule, QuestionCount = 1, MarksPerQuestion = 2m }
            };
            var totals = await draw.TotalsAsync(subjectId, levelId, rules);
            Assert.Equal((4, 6, 6m, 10m), (totals.MinQuestions, totals.MaxQuestions, totals.MinMarks, totals.MaxMarks));
            Assert.True(totals.Varies);

            rules[1].QuestionCount = 3;
            var drawn = await draw.DrawAsync(subjectId, levelId, rules);
            Assert.Contains("only 2 usable reading passages", drawn.Problem);
        }

        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var configure = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Tests/Configure/{testId}"));
        Assert.Contains("Reading passages", configure);
        Assert.Contains("data-passage-sizes=\"2,4\"", configure);
    }

    [Fact]
    public async Task Admins_create_a_passage_add_questions_reorder_them_and_questions_follow_its_subject()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, _) = await AssessmentOfAsync(link);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var text = "CREATED-" + EvaloraFactory.TestCode() + "\n\nMore text.";

        var created = await TestStaff.PostFormAsync(admin, "/Admin/Passages/Edit", new()
        {
            ["Input.Title"] = "Admin passage",
            ["Input.Text"] = text,
            ["Input.SubjectId"] = subjectId.ToString(),
            ["Input.LevelId"] = levelId.ToString(),
            ["Input.IsActive"] = "true"
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        int passageId;
        await using (var db = _factory.CreateDbContext())
        {
            var passage = await db.Passages.SingleAsync(p => p.Text == text);
            passageId = passage.Id;
            Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "passage.created" && a.TargetId == passageId.ToString()));
        }

        // Add two questions through the editor, preselected from the passage page.
        var form = await admin.GetStringAsync($"/Admin/Questions/Create?passageId={passageId}");
        Assert.Contains("data-passage-picker", form);
        foreach (var label in new[] { "First passage question", "Second passage question" })
        {
            var saved = await TestStaff.PostFormAsync(admin, $"/Admin/Questions/Create?passageId={passageId}", new()
            {
                ["Input.QuestionType"] = "TrueFalse",
                ["Input.PassageId"] = passageId.ToString(),
                // A different subject is ignored: the passage decides.
                ["Input.SubjectId"] = "999999",
                ["Input.LevelId"] = levelId.ToString(),
                ["Input.Text"] = label,
                ["Input.CorrectOptionIndex"] = "0",
                ["Input.IsActive"] = "true"
            });
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Contains($"/Admin/Passages/Edit/{passageId}", saved.Headers.Location!.OriginalString);
        }

        List<Question> qs;
        await using (var db = _factory.CreateDbContext())
            qs = await db.Questions.Where(q => q.PassageId == passageId).OrderBy(q => q.PassageOrder).ToListAsync();
        Assert.Equal(["First passage question", "Second passage question"], qs.Select(q => q.Text));
        Assert.All(qs, q => Assert.Equal(subjectId, q.SubjectId));

        // Move the second question up.
        var moved = await TestStaff.PostFormAsync(admin, $"/Admin/Passages/Edit/{passageId}", new(),
            $"/Admin/Passages/Edit/{passageId}?handler=Move&questionId={qs[1].Id}&direction=-1");
        Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(["Second passage question", "First passage question"],
                await db.Questions.Where(q => q.PassageId == passageId).OrderBy(q => q.PassageOrder).Select(q => q.Text).ToListAsync());

        // The passage page and the bank show the questions; a passage with questions can't be deleted.
        var page = WebUtility.HtmlDecode(await admin.GetStringAsync($"/Admin/Passages/Edit/{passageId}"));
        Assert.Contains("First passage question", page);
        await TestStaff.PostFormAsync(admin, $"/Admin/Passages/Edit/{passageId}", new(), $"/Admin/Passages/Edit/{passageId}?handler=Delete");
        await using (var db = _factory.CreateDbContext())
            Assert.True(await db.Passages.AnyAsync(p => p.Id == passageId));
        var bank = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Questions?q=passage+question"));
        Assert.Contains("Admin passage", bank);

        // Moving the passage to another level moves its questions with it.
        int otherLevel;
        await using (var db = _factory.CreateDbContext())
            otherLevel = await db.Levels.Where(l => l.Id != levelId).Select(l => l.Id).FirstAsync();
        await TestStaff.PostFormAsync(admin, $"/Admin/Passages/Edit/{passageId}", new()
        {
            ["Input.Title"] = "Admin passage",
            ["Input.Text"] = text,
            ["Input.SubjectId"] = subjectId.ToString(),
            ["Input.LevelId"] = otherLevel.ToString(),
            ["Input.IsActive"] = "true"
        });
        await using (var db = _factory.CreateDbContext())
            Assert.All(await db.Questions.Where(q => q.PassageId == passageId).ToListAsync(), q => Assert.Equal(otherLevel, q.LevelId));
    }

    [Fact]
    public async Task An_empty_passage_can_be_deleted()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, _) = await AssessmentOfAsync(link);
        var (passageId, _) = await AddPassageAsync(subjectId, levelId, 0);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var response = await TestStaff.PostFormAsync(admin, $"/Admin/Passages/Edit/{passageId}", new(), $"/Admin/Passages/Edit/{passageId}?handler=Delete");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Passages.AnyAsync(p => p.Id == passageId));
        Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "passage.deleted" && a.TargetId == passageId.ToString()));
    }

    [Fact]
    public async Task The_last_question_of_a_needed_passage_is_kept_but_others_can_go()
    {
        var link = await _factory.SeedAssessmentAsync();
        var (subjectId, levelId, testId) = await AssessmentOfAsync(link);
        var (_, qs) = await AddPassageAsync(subjectId, levelId, 2);
        await AddPassageRuleAsync(testId, 1);
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        await TestStaff.PostFormAsync(admin, "/Admin/Questions", new(), $"/Admin/Questions?handler=Delete&id={qs[0]}");
        await TestStaff.PostFormAsync(admin, "/Admin/Questions", new(), $"/Admin/Questions?handler=Delete&id={qs[1]}");
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Questions.AnyAsync(q => q.Id == qs[0]));
        Assert.True(await db.Questions.AnyAsync(q => q.Id == qs[1]));
    }

    private static int CountOf(string haystack, string needle)
    {
        var count = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
