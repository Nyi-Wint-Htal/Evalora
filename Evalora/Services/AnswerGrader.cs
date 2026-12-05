using System.Text.Json;
using Evalora.Models;

namespace Evalora.Services;

// Server-side grading of a single answer against the attempt's
// answer-key snapshot. Moved unchanged from the Take page model.
public static class AnswerGrader
{
    public static (bool IsCorrect, decimal AwardedMarks) GradeAnswer(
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

            // Short answers are marked by a teacher (manual grade on the review page).
            case "ShortAnswer":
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

}
