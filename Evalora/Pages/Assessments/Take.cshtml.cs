using System.Text.Json;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Pages.Assessments;

public class Take : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly AttemptAccessService _access;
    private readonly AttemptSubmissionService _submissions;

    public Take(
        EvaloraDbContext context,
        AttemptAccessService access,
        AttemptSubmissionService submissions)
    {
        _context = context;
        _access = access;
        _submissions = submissions;
    }

    public TestAttempt? Attempt { get; private set; }

    public Test? Assessment { get; private set; }

    public List<StudentQuestion> Questions { get; private set; } = new();

    public Dictionary<int, string> SavedAnswers { get; private set; } = new();

    // Shown to the student so they can resume on another device.
    public string? ResumeCode { get; private set; }

    // True when this browser does not hold the attempt's access token
    // (e.g. the attempt was resumed on another device).
    public bool AccessDenied { get; private set; }

    public Guid LinkPublicId { get; private set; }

    [BindProperty]
    public Dictionary<int, string> Answers { get; set; } = new();
    [BindProperty]
    public bool AutoSubmit { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid publicId, Guid attemptPublicId)
    {
        LinkPublicId = publicId;

        Attempt = await _context.TestAttempts
            .AsNoTracking()
            .Include(a => a.Test).ThenInclude(t => t.Subject)
            .Include(a => a.Test).ThenInclude(t => t.Level)
            .Include(a => a.TeacherAssessment)
            .Include(a => a.Questions)
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a =>
                a.AttemptPublicId == attemptPublicId &&
                a.TeacherAssessment != null &&
                a.TeacherAssessment.PublicId == publicId);
                // Not filtered by IsPublished: an attempt already started can be
                // finished (and its result seen) after the assessment is unpublished.

        if (Attempt == null)
        {
            return NotFound();
        }

        if (!_access.HasAccess(Request, Attempt))
        {
            // Show guidance instead of the questions.
            AccessDenied = true;
            Assessment = Attempt.Test;
            return Page();
        }

        if (Attempt.IsCompleted)
        {
            return RedirectToPage("./Results", new { publicId, attemptPublicId });
        }

        // After the deadline plus grace period, finalise from autosaves.
        // During the grace period the page still renders so the browser's
        // automatic submission can deliver the latest answers.
        if (_submissions.IsBeyondGrace(Attempt, DateTime.UtcNow) &&
            await _submissions.FinalizeIfExpiredAsync(Attempt.Id))
        {
            return RedirectToPage("./Results", new { publicId, attemptPublicId });
        }

        Assessment = Attempt.Test;
        ResumeCode = _access.ReadCookie(Request, Attempt.AttemptPublicId)?.ResumeCode;

        SavedAnswers = Attempt.Answers
            .Where(answer => !string.IsNullOrWhiteSpace(answer.AnswerDataJson))
            .ToDictionary(answer => answer.AttemptQuestionId, answer => answer.AnswerDataJson!);

        Questions = Attempt.Questions
            .OrderBy(q => q.SortOrder)
            .Select(CreateStudentQuestion)
            .ToList();

        return Page();
    }

    public async Task<IActionResult> OnPostSaveProgressAsync(
        Guid publicId,
        Guid attemptPublicId)
    {
        var attemptId = await AuthorizeAttemptAsync(publicId, attemptPublicId);
        if (attemptId == null) return StatusCode(StatusCodes.Status403Forbidden);

        var outcome = await _submissions.SaveProgressAsync(attemptId.Value, Answers);

        return outcome switch
        {
            AttemptSubmissionService.SaveOutcome.Saved => new JsonResult(new { saved = true }),
            AttemptSubmissionService.SaveOutcome.NotFound => NotFound(),
            // Completed, past the deadline, or a conflicting write: the
            // browser stops autosaving (and submits if the timer expired).
            _ => StatusCode(StatusCodes.Status409Conflict)
        };
    }

    public async Task<IActionResult> OnPostSubmitAsync(
        Guid publicId,
        Guid attemptPublicId)
    {
        var attemptId = await AuthorizeAttemptAsync(publicId, attemptPublicId);

        // Without access, show the GET page, which explains how to resume.
        if (attemptId == null)
            return RedirectToPage("./Take", new { publicId, attemptPublicId });

        var outcome = await _submissions.SubmitAsync(
            attemptId.Value,
            Answers,
            AutoSubmit);

        return outcome switch
        {
            AttemptSubmissionService.SubmitOutcome.NotFound => NotFound(),
            AttemptSubmissionService.SubmitOutcome.NoQuestions =>
                BadRequest("This attempt has no questions."),
            // Completed now, completed earlier (double submit), or a
            // conflicting write that completed it: show the result page.
            _ => RedirectToPage("./Results", new { publicId, attemptPublicId })
        };
    }

    // Returns the internal attempt id when the link matches and this
    // browser holds the attempt's access token; otherwise null.
    private async Task<int?> AuthorizeAttemptAsync(Guid publicId, Guid attemptPublicId)
    {
        var attempt = await _context.TestAttempts
            .AsNoTracking()
            .FirstOrDefaultAsync(a =>
                a.AttemptPublicId == attemptPublicId &&
                a.TeacherAssessment != null &&
                a.TeacherAssessment.PublicId == publicId);
                // Not filtered by IsPublished: an attempt already started can be
                // finished (and its result seen) after the assessment is unpublished.

        return attempt != null && _access.HasAccess(Request, attempt)
            ? attempt.Id
            : null;
    }

    public class StudentQuestion
    {
        public int Id { get; init; }
        public string QuestionText { get; init; } = string.Empty;
        public string QuestionType { get; init; } = string.Empty;
        public int SortOrder { get; init; }
        public decimal Marks { get; init; }
        public int? PassageGroup { get; init; }
        public string? PassageTitle { get; init; }
        public string? PassageText { get; init; }
        public List<StudentOption> Options { get; set; } = new();
        public List<string> Items { get; set; } = new();
        public List<string> LeftItems { get; set; } = new();
        public List<string> RightItems { get; set; } = new();
    }

    public class StudentOption
    {
        public string Text { get; init; } = string.Empty;
        public int DisplayOrder { get; init; }
    }

private static StudentQuestion CreateStudentQuestion(
    AttemptQuestion question)
{
    var result = new StudentQuestion
    {
        Id = question.Id,
        QuestionText = question.QuestionText,
        QuestionType = question.QuestionType,
        SortOrder = question.SortOrder,
        Marks = question.Marks,
        PassageGroup = question.PassageGroup,
        PassageTitle = question.PassageTitle,
        PassageText = question.PassageText
    };

    if (string.IsNullOrWhiteSpace(question.QuestionDataJson))
        return result;

    try
    {
        using var document = JsonDocument.Parse(
            question.QuestionDataJson);

        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            return result;

        // Read options safely.
        if (TryGetPropertyIgnoreCase(root, "options", out var options) &&
            options.ValueKind == JsonValueKind.Array)
        {
            result.Options = options.EnumerateArray()
                .Where(option =>
                    option.ValueKind == JsonValueKind.Object)
                .Select(option =>
                {
                    var text = TryGetPropertyIgnoreCase(
                        option, "text", out var textElement) &&
                        textElement.ValueKind == JsonValueKind.String
                            ? textElement.GetString() ?? string.Empty
                            : string.Empty;

                    var displayOrder =
                        TryGetPropertyIgnoreCase(
                            option, "displayOrder", out var orderElement) &&
                        orderElement.TryGetInt32(out var order)
                            ? order
                            : 0;

                    return new StudentOption
                    {
                        Text = text,
                        DisplayOrder = displayOrder
                    };
                })
                .OrderBy(option => option.DisplayOrder)
                .ToList();
        }

        // Read sentence-ordering items safely.
        if (TryGetPropertyIgnoreCase(root, "items", out var items) &&
            items.ValueKind == JsonValueKind.Array)
        {
            result.Items = items.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .ToList();
        }

        // Read matching questions safely.
        if (TryGetPropertyIgnoreCase(root, "leftItems", out var leftItems) &&
            leftItems.ValueKind == JsonValueKind.Array)
        {
            result.LeftItems = leftItems.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .ToList();
        }

        if (TryGetPropertyIgnoreCase(root, "rightItems", out var rightItems) &&
            rightItems.ValueKind == JsonValueKind.Array)
        {
            result.RightItems = rightItems.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .ToList();
        }
    }
    catch (JsonException)
    {
        // Invalid snapshot JSON should not crash the entire page.
        // The question will render without its options or items.
    }

    return result;
}

private static bool TryGetPropertyIgnoreCase(
    JsonElement element,
    string propertyName,
    out JsonElement value)
{
    if (element.ValueKind == JsonValueKind.Object)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(
                    property.Name,
                    propertyName,
                    StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
    }

    value = default;
    return false;
}
}
