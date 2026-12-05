using System.Security.Claims;
using System.Text.Json;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Evalora.Ui;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages;

[Authorize(Roles = "Teacher,Admin")]
public class AttemptReviewModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly AttemptReviewService _review;

    public AttemptReviewModel(EvaloraDbContext context, AttemptReviewService review)
    {
        _context = context;
        _review = review;
    }

    public TestAttempt Attempt { get; private set; } = null!;

    public List<ReviewedQuestion> Questions { get; private set; } = new();

    /// <summary>Without JavaScript, ?confirm=delete shows the deletion dialog inline.</summary>
    [BindProperty(SupportsGet = true, Name = "confirm")]
    public string? Confirm { get; set; }

    public bool ShowDeleteDialog => Confirm == "delete";

    public int CorrectCount => Questions.Count(q => q.IsCorrect == true);

    public int NeedsMarkingCount => Questions.Count(q => q.NeedsMarking);

    public decimal? Percentage =>
        Attempt.Score is decimal s && Attempt.MaxScore is decimal m && m > 0 ? s * 100m / m : null;

    public async Task<IActionResult> OnGetAsync(int attemptId) =>
        await LoadAsync(attemptId) ? Page() : NotFound();

    /// <summary>A post without a handler changes nothing; show the page again.</summary>
    public IActionResult OnPost(int attemptId) => RedirectToPage(new { attemptId });

    /// <summary>Manual grade: verdict "correct" or "incorrect", and points.</summary>
    public async Task<IActionResult> OnPostGradeAsync(int attemptId, int answerId, string? verdict, string? points)
    {
        if (AttemptReviewService.Reviewer.From(User) is not { } reviewer) return Forbid();

        AttemptReviewService.GradeResult result = verdict is "correct" or "incorrect"
            ? await _review.SetGradeAsync(reviewer, attemptId, answerId, verdict == "correct", points)
            : new(AttemptReviewService.Outcome.Invalid, "Choose Correct or Incorrect.", "verdict");
        return await AfterGradeAsync(attemptId, answerId, result, "Grade saved.", points, verdict);
    }

    /// <summary>Removes a manual override; the automatic grade applies again.</summary>
    public async Task<IActionResult> OnPostResetGradeAsync(int attemptId, int answerId)
    {
        if (AttemptReviewService.Reviewer.From(User) is not { } reviewer) return Forbid();

        var result = await _review.ResetGradeAsync(reviewer, attemptId, answerId);
        return await AfterGradeAsync(attemptId, answerId, result, "Automatic grade restored.", null, null);
    }

    private bool WantsFragment => Request.Headers["X-Evalora-Fragment"] == "review";

    private async Task<IActionResult> AfterGradeAsync(
        int attemptId, int answerId, AttemptReviewService.GradeResult result, string success, string? points, string? verdict)
    {
        if (result.Outcome == AttemptReviewService.Outcome.NotFound) return NotFound();

        if (!await LoadAsync(attemptId)) return NotFound();
        var card = Questions.FirstOrDefault(q => q.AnswerId == answerId);
        if (card is null) return NotFound();

        if (result.Outcome != AttemptReviewService.Outcome.Saved)
        {
            // Keep the editor open with what was typed and the reason.
            card.EditorOpen = true;
            card.Error = result.Error;
            card.PostedPoints = points;
            card.PostedVerdict = verdict;
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return WantsFragment ? Partial("_AttemptReviewUpdate", this) : Page();
        }

        card.Saved = success;
        if (WantsFragment) return Partial("_AttemptReviewUpdate", this);
        TempData["SuccessMessage"] = $"{success} Question {card.QuestionNumber}: {UiFormat.Marks(card.MarksAwarded)} / {UiFormat.Marks(card.MarksAvailable)}.";
        return Redirect(Url.Page("/AttemptReview", new { attemptId }) + $"#q-{card.QuestionNumber}");
    }

    /// <summary>Permanent deletion. The form must carry confirm=delete.</summary>
    public async Task<IActionResult> OnPostDeleteAsync(int attemptId, string? confirmDelete, int? testId, int? teacherAssessmentId)
    {
        if (AttemptReviewService.Reviewer.From(User) is not { } reviewer) return Forbid();
        if (confirmDelete != "delete")
        {
            TempData["ErrorMessage"] = "Confirm the deletion to delete this submission.";
            return RedirectToPage(new { attemptId, confirm = "delete" });
        }

        var result = await _review.DeleteAsync(reviewer, attemptId);
        switch (result.Outcome)
        {
            case AttemptReviewService.DeleteOutcome.Deleted:
                TempData["SuccessMessage"] = "Submission permanently deleted.";
                return Redirect(ListUrl(reviewer, result.TestId, result.TeacherAssessmentId));
            case AttemptReviewService.DeleteOutcome.NotFound:
                // Already deleted (a double click or a second tab), or not this reviewer's.
                TempData["SuccessMessage"] = "This submission has already been deleted.";
                return Redirect(ListUrl(reviewer, testId, teacherAssessmentId));
            default:
                TempData["ErrorMessage"] = "The submission couldn't be deleted. Nothing was changed; please try again.";
                return RedirectToPage(new { attemptId });
        }
    }

    // Only page URLs are built from posted ids; each list page checks access itself.
    private string ListUrl(AttemptReviewService.Reviewer reviewer, int? testId, int? teacherAssessmentId) =>
        reviewer.IsAdmin
            ? (testId is int t ? Url.Page("/Tests/Results", new { area = "Admin", id = t }) : Url.Page("/Tests/Index", new { area = "Admin" }))!
            : (teacherAssessmentId is int ta ? Url.Page("/Results", new { area = "Teacher", id = ta }) : Url.Page("/Index", new { area = "Teacher" }))!;

    private async Task<bool> LoadAsync(int attemptId)
    {
        if (AttemptReviewService.Reviewer.From(User) is not { } reviewer) return false;

        var attempt = await _review.Reviewable(reviewer)
            .AsNoTracking()
            .Include(a => a.Test)
            .Include(a => a.TeacherAssessment)
            .Include(a => a.Questions)
            .Include(a => a.Answers)
                .ThenInclude(a => a.ManuallyGradedBy)
            .AsSplitQuery()
            .FirstOrDefaultAsync(a => a.Id == attemptId);

        if (attempt == null)
        {
            return false;
        }

        Attempt = attempt;

        Questions = attempt.Questions
            .OrderBy(q => q.SortOrder)
            .Select(q =>
            {
                var answer = attempt.Answers.FirstOrDefault(a => a.AttemptQuestionId == q.Id);

                return new ReviewedQuestion
                {
                    AnswerId = answer?.Id,
                    QuestionNumber = q.SortOrder,
                    QuestionText = q.QuestionText,
                    QuestionType = q.QuestionType,
                    MarksAvailable = q.Marks,
                    Answer = FormatJson(answer?.AnswerDataJson),
                    IsCorrect = answer?.IsCorrect,
                    MarksAwarded = answer?.AwardedMarks ?? 0m,
                    IsManual = answer?.HasManualOverride == true,
                    AutoIsCorrect = answer?.AutoIsCorrect,
                    AutoMarks = answer?.AutoAwardedMarks ?? 0m,
                    NeedsMarking = ShortAnswer.Is(q.QuestionType) && answer?.HasManualOverride != true,
                    Guide = ShortAnswer.Is(q.QuestionType) ? ShortAnswer.ReadGuideFromAnswerKey(q.AnswerKeyJson) : null,
                    GradedBy = answer?.ManuallyGradedBy?.FullName,
                    GradedAt = answer?.ManuallyGradedAt,
                    PassageTitle = q.PassageText == null ? null : q.PassageTitle,
                    PassageText = q.PassageText,
                    PassageGroup = q.PassageText == null ? null : q.PassageGroup
                };
            })
            .ToList();

        var ranges = Evalora.Ui.SharedPassageView.Ranges(Questions.Select(q => q.PassageGroup).ToList());
        for (var i = 0; i < Questions.Count; i++)
        {
            if (ranges[i] is not { } r) continue;
            Questions[i].PassageFirst = Questions[r.First - 1].QuestionNumber;
            Questions[i].PassageLast = Questions[r.Last - 1].QuestionNumber;
        }

        return true;
    }

    private static string FormatJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "(No answer provided)";
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var text = FormatElement(document.RootElement);

            return string.IsNullOrWhiteSpace(text) ? "(No answer provided)" : text;
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static string FormatElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return element.GetString() ?? string.Empty;

            case JsonValueKind.Array:
                return string.Join(
                    ", ",
                    element.EnumerateArray()
                        .Select(FormatElement));

            case JsonValueKind.Object:
                return string.Join(
                    "; ",
                    element.EnumerateObject()
                        .Select(p =>
                            $"{p.Name}: {FormatElement(p.Value)}"));

            case JsonValueKind.True:
                return "True";

            case JsonValueKind.False:
                return "False";

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return "(No answer provided)";

            default:
                return element.ToString();
        }
    }

    /// <summary>Model of one question card (_AttemptReviewCard).</summary>
    public sealed record Card(int AttemptId, ReviewedQuestion Question);

    public class ReviewedQuestion
    {
        public int? AnswerId { get; set; }

        public int QuestionNumber { get; set; }

        public string QuestionText { get; set; } = string.Empty;

        public string QuestionType { get; set; } = string.Empty;

        public decimal MarksAvailable { get; set; }

        public string Answer { get; set; } = string.Empty;

        /// <summary>Effective result (manual override if present).</summary>
        public bool? IsCorrect { get; set; }

        public decimal MarksAwarded { get; set; }

        public bool IsManual { get; set; }

        public bool? AutoIsCorrect { get; set; }

        public decimal AutoMarks { get; set; }

        public string? GradedBy { get; set; }

        /// <summary>A short answer no teacher has marked yet (counts as 0 marks until then).</summary>
        public bool NeedsMarking { get; set; }

        /// <summary>The question's marking guide (short answers), shown only to reviewers.</summary>
        public string? Guide { get; set; }

        public DateTime? GradedAt { get; set; }

        /// <summary>Shared reading passage this question belongs to (snapshot), if any.</summary>
        public int? PassageGroup { get; set; }
        public string? PassageTitle { get; set; }
        public string? PassageText { get; set; }
        /// <summary>Numbers of the first and last question that share the passage.</summary>
        public int PassageFirst { get; set; }
        public int PassageLast { get; set; }

        // Editor state after a post.
        public bool EditorOpen { get; set; }
        public string? Error { get; set; }
        public string? PostedPoints { get; set; }
        public string? PostedVerdict { get; set; }
        public string? Saved { get; set; }
    }
}
