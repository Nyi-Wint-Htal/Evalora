using System.Text.Json;

namespace Evalora.Services;

/// <summary>
/// Short answer questions: students write a few sentences and a teacher marks
/// the answer by hand on the review page. Automatic grading gives 0 marks
/// until then. An optional marking guide (model answer) is kept in the
/// question's configuration and is shown only to teachers.
/// </summary>
public static class ShortAnswer
{
    public const string Type = "ShortAnswer";

    /// <summary>Longest marking guide a teacher can save.</summary>
    public const int GuideMaxLength = 2000;

    /// <summary>Longest answer a student can type.</summary>
    public const int AnswerMaxLength = 5000;

    public static bool Is(string? questionType) => questionType == Type;

    /// <summary>The trimmed guide, or null when empty.</summary>
    public static string? CleanGuide(string? guide) =>
        string.IsNullOrWhiteSpace(guide) ? null : Evalora.Ui.QuestionTextLayout.Normalize(guide);

    public static string Configuration(string? guide) => JsonSerializer.Serialize(new { guide = CleanGuide(guide) });

    /// <summary>Reads the guide from a question's configuration JSON (null when none or unreadable).</summary>
    public static string? ReadGuide(string? configurationJson)
    {
        if (string.IsNullOrWhiteSpace(configurationJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(configurationJson);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("guide", out var guide) &&
                   guide.ValueKind == JsonValueKind.String
                ? CleanGuide(guide.GetString())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the guide from an attempt question's answer-key snapshot.</summary>
    public static string? ReadGuideFromAnswerKey(string? answerKeyJson)
    {
        if (string.IsNullOrWhiteSpace(answerKeyJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(answerKeyJson);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("configurationJson", out var config) &&
                   config.ValueKind == JsonValueKind.String
                ? ReadGuide(config.GetString())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Counts short answers still waiting for a teacher's mark.</summary>
public static class ShortAnswerMarking
{
    /// <summary>Unmarked short answers per attempt (attempts with none are left out).</summary>
    public static async Task<Dictionary<int, int>> UnmarkedByAttemptAsync(
        Evalora.Data.EvaloraDbContext db, IReadOnlyCollection<int> attemptIds)
    {
        if (attemptIds.Count == 0) return new();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToDictionaryAsync(
            db.SubmissionAnswers
                .Where(a => attemptIds.Contains(a.TestAttemptId) &&
                            a.AttemptQuestion.QuestionType == ShortAnswer.Type &&
                            a.ManualIsCorrect == null)
                .GroupBy(a => a.TestAttemptId)
                .Select(g => new { g.Key, Count = g.Count() }),
            x => x.Key, x => x.Count);
    }
}
