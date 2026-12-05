using System.Text.RegularExpressions;

namespace Evalora.Ui;

/// <summary>
/// Splits question text so long questions are easy to read.
/// Paragraphs (separated by a blank line) before the last one form a reading passage;
/// the last paragraph is the question itself. Single line breaks are kept.
/// </summary>
public sealed partial record QuestionTextLayout(IReadOnlyList<string> Passage, string Prompt, bool IsLong)
{
    /// <summary>One paragraph longer than this is shown in a reading style.</summary>
    public const int LongLength = 280;

    /// <summary>Longest question text a teacher can save (reading passages included).</summary>
    public const int MaxLength = 10000;

    public static QuestionTextLayout Of(string? text)
    {
        var normalized = Normalize(text);
        var paragraphs = Paragraphs().Split(normalized)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToList();
        if (paragraphs.Count == 0) return new([], "", false);
        var prompt = paragraphs[^1];
        var passage = paragraphs.Take(paragraphs.Count - 1).ToList();
        return new(passage, prompt, passage.Count > 0 || prompt.Length > LongLength || prompt.Contains('\n'));
    }

    /// <summary>Paragraphs of a text (split on blank lines), e.g. a shared reading passage.</summary>
    public static IReadOnlyList<string> SplitParagraphs(string? text) =>
        Paragraphs().Split(Normalize(text)).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();

    /// <summary>Unifies line endings and trims the ends of each line.</summary>
    public static string Normalize(string? text) =>
        string.Join('\n', (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd())).Trim();

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex Paragraphs();
}

/// <summary>Model for the _QuestionText partial.</summary>
public sealed record QuestionTextView(string Text, string Id, bool Focusable = false, bool SubHeading = false);

/// <summary>
/// Model for the _SharedPassage partial: a reading passage shared by questions
/// <see cref="First"/> to <see cref="Last"/> (1-based numbers in the paper).
/// <see cref="Reminder"/> shows it folded, for the group's later questions.
/// </summary>
public sealed record SharedPassageView(string? Title, string Text, string Id, int First, int Last, bool Reminder = false)
{
    public string Range => First == Last ? $"question {First}" : $"questions {First}–{Last}";

    /// <summary>
    /// For each position in a paper, the passage group's first and last question numbers
    /// (1-based), or null for a standalone question.
    /// </summary>
    public static (int First, int Last)?[] Ranges(IReadOnlyList<int?> groups)
    {
        var result = new (int, int)?[groups.Count];
        for (var i = 0; i < groups.Count; i++)
        {
            if (groups[i] is not { } g) continue;
            if (i > 0 && groups[i - 1] == g) { result[i] = result[i - 1]; continue; }
            var end = i;
            while (end + 1 < groups.Count && groups[end + 1] == g) end++;
            result[i] = (i + 1, end + 1);
        }
        return result;
    }
}
