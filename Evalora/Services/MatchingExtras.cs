using System.Text.Json;

namespace Evalora.Services;

/// <summary>
/// Extra answers of a matching question: answers that match no item. They are
/// stored in the question's configuration as <c>"extras"</c> next to
/// <c>"pairs"</c>, shown to students mixed in with the real answers, and never
/// correct. Grading only looks at <c>"pairs"</c>, so choosing an extra answer
/// for an item simply makes that item wrong.
/// </summary>
public static class MatchingExtras
{
    public const string Property = "extras";

    /// <summary>Trimmed, non-empty extra answers in the order entered.</summary>
    public static List<string> Clean(IEnumerable<string?>? items) =>
        (items ?? []).Select(i => i?.Trim() ?? "").Where(i => i.Length > 0).ToList();

    /// <summary>What is wrong with the extra answers, or null.</summary>
    public static string? Problem(IReadOnlyCollection<string> extras, IEnumerable<string?> rightItems)
    {
        if (extras.Distinct(StringComparer.OrdinalIgnoreCase).Count() != extras.Count)
            return "Extra answers must be unique.";
        var answers = rightItems.Select(r => r?.Trim() ?? "").Where(r => r.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var clash = extras.FirstOrDefault(answers.Contains);
        return clash is null ? null : $"\"{clash}\" is already a matching answer, so it can't also be an extra answer.";
    }

    /// <summary>The extra answers stored in a matching configuration (none for older questions).</summary>
    public static List<string> Read(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(Property, out var extras) && extras.ValueKind == JsonValueKind.Array
            ? extras.EnumerateArray().Select(e => e.GetString() ?? "").Where(e => e.Length > 0).ToList()
            : [];

    public static List<string> Read(string? configurationJson)
    {
        if (string.IsNullOrWhiteSpace(configurationJson)) return [];
        using var doc = JsonDocument.Parse(configurationJson);
        return Read(doc.RootElement);
    }
}
