using System.Security.Claims;
using System.Text.Json;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages;

[Authorize(Roles = "Teacher,Admin")]
public class AttemptReviewModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public AttemptReviewModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public TestAttempt Attempt { get; private set; } = null!;

    public List<ReviewedQuestion> Questions { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(int attemptId)
    {
        var isAdmin = User.IsInRole("Admin");
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!isAdmin && string.IsNullOrEmpty(userId))
        {
            return Forbid();
        }

        var query = _context.TestAttempts
            .AsNoTracking()
            .Include(a => a.Test)
            .Include(a => a.TeacherAssessment)
            .Include(a => a.Questions)
            .ThenInclude(q => q.SubmissionAnswers)
            .Where(a =>
                a.Id == attemptId &&
                a.IsCompleted &&
                a.SubmittedAt != null);

        // Teachers may review only their own assessments.
        if (!isAdmin)
        {
            query = query.Where(a =>
                a.TeacherAssessment != null &&
                a.TeacherAssessment.TeacherId == userId);
        }

        var attempt = await query.FirstOrDefaultAsync();

        if (attempt == null)
        {
            return NotFound();
        }

        Attempt = attempt;

        Questions = attempt.Questions
            .OrderBy(q => q.SortOrder)
            .Select(q =>
            {
                var answer = q.SubmissionAnswers
                    .FirstOrDefault(a =>
                        a.TestAttemptId == attempt.Id);

                return new ReviewedQuestion
                {
                    QuestionNumber = q.SortOrder,
                    QuestionText = q.QuestionText,
                    QuestionType = q.QuestionType,
                    MarksAvailable = q.Marks,
                    Answer = FormatJson(answer?.AnswerDataJson),
                    IsCorrect = answer?.IsCorrect,
                    MarksAwarded = answer?.AwardedMarks ?? 0m
                };
            })
            .ToList();

        return Page();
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
            var root = document.RootElement;

            return FormatElement(root);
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

    public class ReviewedQuestion
    {
        public int QuestionNumber { get; set; }

        public string QuestionText { get; set; } = string.Empty;

        public string QuestionType { get; set; } = string.Empty;

        public decimal MarksAvailable { get; set; }

        public string Answer { get; set; } = string.Empty;

        public bool? IsCorrect { get; set; }

        public decimal MarksAwarded { get; set; }
    }
}