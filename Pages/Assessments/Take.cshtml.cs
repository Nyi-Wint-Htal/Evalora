using System.Text.Json;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Pages.Assessments;

public class Take : PageModel
{
    private readonly EvaloraDbContext _context;

    public Take(EvaloraDbContext context)
    {
        _context = context;
    }

    public TestAttempt? Attempt { get; private set; }

    public Test? Assessment { get; private set; }

    public List<StudentQuestion> Questions { get; private set; } = new();
    
    [BindProperty]
    public Dictionary<int, string> Answers { get; set; } = new();
    [BindProperty]
    public bool ScoreSharingConsent { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid publicId, int attemptId)
    {
        Attempt = await _context.TestAttempts
            .AsNoTracking()
            .Include(a => a.Test)
            .Include(a => a.TeacherAssessment)
            .Include(a => a.Questions)
            .FirstOrDefaultAsync(a =>
                a.Id == attemptId &&
                a.TeacherAssessment != null &&
                a.TeacherAssessment.PublicId == publicId &&
                a.Test.IsPublished);
        
        if (Attempt == null)
        {
            return NotFound();
        }

        Assessment = Attempt.Test;
        Questions = Attempt.Questions
            .OrderBy(q => q.SortOrder)
            .Select(CreateStudentQuestion)
            .ToList();

        return Page();
    }
    
   public async Task<IActionResult> OnPostSubmitAsync(
    Guid publicId,
    int attemptId)
{
    var attempt = await _context.TestAttempts
        .Include(a => a.Test)
        .Include(a => a.TeacherAssessment)
        .Include(a => a.Questions)
        .Include(a => a.Answers)
        .FirstOrDefaultAsync(a =>
            a.Id == attemptId &&
            a.TeacherAssessment != null &&
            a.TeacherAssessment.PublicId == publicId &&
            a.Test.IsPublished);
    
    if (attempt == null)
    {
        return NotFound();
    }

    // Do not allow an attempt to be submitted more than once.
    if (attempt.IsCompleted)
    {
        return RedirectToPage(
            "./Results",
            new { publicId, attemptId });
    }

    if (attempt.Questions.Count == 0)
    {
        return BadRequest("This attempt has no questions.");
    }

    // Calculate the maximum possible score.
    var maxScore = attempt.Questions.Sum(q => q.Marks);

    decimal totalScore = 0;

    var submittedAt = DateTime.UtcNow;

    // Store each answer directly against the attempt.
    foreach (var question in attempt.Questions
                 .OrderBy(q => q.SortOrder))
    {
        Answers.TryGetValue(question.Id, out var submittedAnswer);

        submittedAnswer ??= string.Empty;

        var (isCorrect, awardedMarks) =
            GradeAnswer(question, submittedAnswer);

        totalScore += awardedMarks;

        attempt.Answers.Add(new SubmissionAnswer
        {
            TestAttemptId = attempt.Id,
            AttemptQuestionId = question.Id,

            AnswerDataJson = string.IsNullOrWhiteSpace(submittedAnswer)
                ? null
                : submittedAnswer,

            IsCorrect = isCorrect,
            AwardedMarks = awardedMarks
        });
    }

    // Store the result directly on the attempt.
    attempt.Score = totalScore;
    attempt.MaxScore = maxScore;

    attempt.SubmittedAt = submittedAt;
    attempt.CompletedAt = submittedAt;
    attempt.IsCompleted = true;

    // Store the student's consent choice.
    attempt.ScoreSharingConsent = ScoreSharingConsent;

    attempt.ConsentUpdatedAt = ScoreSharingConsent
        ? submittedAt
        : null;

    await _context.SaveChangesAsync();

    return RedirectToPage(
        "./Results",
        new { publicId, attemptId });
}
    private static (bool IsCorrect, decimal AwardedMarks) GradeAnswer(
    AttemptQuestion question,
    string submittedAnswer)
{
    if (string.IsNullOrWhiteSpace(submittedAnswer) ||
        string.IsNullOrWhiteSpace(question.AnswerKeyJson))
    {
        return (false, 0m);
    }

    try
    {
        using var answerDocument = JsonDocument.Parse(submittedAnswer);
        using var keyDocument = JsonDocument.Parse(question.AnswerKeyJson);

        var answer = answerDocument.RootElement;
        var key = keyDocument.RootElement;

        var acceptedAnswers = key
            .GetProperty("acceptedAnswers")
            .EnumerateArray()
            .Select(x => Normalize(x.GetString() ?? string.Empty))
            .Where(x => x.Length > 0)
            .ToHashSet();

        bool correct;

        switch (question.QuestionType)
        {
            case "MultipleChoice":
            case "TrueFalse":
            case "FillInTheBlank":
                correct = acceptedAnswers.Contains(
                    Normalize(ReadStringAnswer(answer)));
                break;

            case "MultipleSelect":
            {
                var selected = ReadStringArray(answer)
                    .Select(Normalize)
                    .Where(x => x.Length > 0)
                    .ToHashSet();

                correct = selected.Count == acceptedAnswers.Count &&
                          selected.SetEquals(acceptedAnswers);
                break;
            }

            case "Matching":
            {
                var configurationJson =
                    key.GetProperty("configurationJson").GetString();

                using var configuration = JsonDocument.Parse(
                    string.IsNullOrWhiteSpace(configurationJson)
                        ? "{}"
                        : configurationJson);

                var correctPairs = configuration.RootElement
                    .GetProperty("pairs")
                    .EnumerateArray()
                    .ToDictionary(
                        pair => Normalize(
                            pair.GetProperty("left").GetString() ?? ""),
                        pair => Normalize(
                            pair.GetProperty("right").GetString() ?? ""));

                var submittedPairs = ReadStringDictionary(answer)
                    .ToDictionary(
                        pair => Normalize(pair.Key),
                        pair => Normalize(pair.Value));

                correct = submittedPairs.Count == correctPairs.Count &&
                          correctPairs.Count > 0 &&
                          correctPairs.All(pair =>
                              submittedPairs.TryGetValue(
                                  pair.Key, out var value) &&
                              value == pair.Value);

                break;
            }

            case "SentenceOrdering":
            {
                var configurationJson =
                    key.GetProperty("configurationJson").GetString();

                using var configuration = JsonDocument.Parse(
                    string.IsNullOrWhiteSpace(configurationJson)
                        ? "{}"
                        : configurationJson);

                var correctOrder = configuration.RootElement
                    .GetProperty("items")
                    .EnumerateArray()
                    .Select(x => Normalize(x.GetString() ?? ""))
                    .ToList();

                var submittedOrder = ReadStringArray(answer)
                    .Select(Normalize)
                    .ToList();

                correct = submittedOrder.SequenceEqual(correctOrder);
                break;
            }

            default:
                return (false, 0m);
        }

        return correct
            ? (true, question.Marks)
            : (false, 0m);
    }
    catch (JsonException)
    {
        return (false, 0m);
    }
    catch (InvalidOperationException)
    {
        return (false, 0m);
    }
    catch (KeyNotFoundException)
    {
        return (false, 0m);
    }
    catch (ArgumentException)
    {
        return (false, 0m);
    }
}

private static string ReadStringAnswer(JsonElement answer)
{
    return answer.ValueKind switch
    {
        JsonValueKind.String => answer.GetString() ?? string.Empty,

        JsonValueKind.Object when answer.TryGetProperty(
            "value", out var value) &&
            value.ValueKind == JsonValueKind.String
            => value.GetString() ?? string.Empty,

        _ => string.Empty
    };
}

private static List<string> ReadStringArray(JsonElement answer)
{
    if (answer.ValueKind == JsonValueKind.Array)
    {
        return answer.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString() ?? string.Empty)
            .ToList();
    }

    if (answer.ValueKind == JsonValueKind.Object &&
        answer.TryGetProperty("values", out var values) &&
        values.ValueKind == JsonValueKind.Array)
    {
        return values.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString() ?? string.Empty)
            .ToList();
    }

    return new List<string>();
}

private static Dictionary<string, string> ReadStringDictionary(
    JsonElement answer)
{
    if (answer.ValueKind == JsonValueKind.Object &&
        answer.TryGetProperty("pairs", out var pairs) &&
        pairs.ValueKind == JsonValueKind.Object)
    {
        return pairs.EnumerateObject()
            .Where(x => x.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(
                x => x.Name,
                x => x.Value.GetString() ?? string.Empty);
    }

    if (answer.ValueKind == JsonValueKind.Object)
    {
        return answer.EnumerateObject()
            .Where(x => x.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(
                x => x.Name,
                x => x.Value.GetString() ?? string.Empty);
    }

    return new Dictionary<string, string>();
}

private static string Normalize(string value)
{
    return string.Join(
        " ",
        value.Trim()
            .Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries))
        .ToUpperInvariant();
}

    public class StudentQuestion
    {
        public int Id { get; init; }
        public string QuestionText { get; init; } = string.Empty;
        public string QuestionType { get; init; } = string.Empty;
        public int SortOrder { get; init; }
        public decimal Marks { get; init; }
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
        Marks = question.Marks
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
