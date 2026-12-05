namespace Evalora.Ui;

// One breadcrumb step. The last crumb (current page) has no link.
public sealed record Crumb(string Label, string? Href = null);

public static class UiFormat
{
    // Formats a percentage for display, or an em dash when there is no data.
    public static string Percent(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.#") + "%" : "—";

    public static string Marks(decimal value) => value.ToString("0.##");

    public static string Initials(string? name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2) return $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant();
        return parts.Length == 1 ? parts[0][..1].ToUpperInvariant() : "?";
    }

    // Bangkok-local (server TZ) time from a UTC timestamp, e.g. "03 Dec 2026, 22:33".
    public static string DateTime(DateTime utc) =>
        DateTime_(utc).ToString("dd MMM yyyy, HH:mm", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    public static string Date(DateTime utc) =>
        DateTime_(utc).ToString("dd MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    public static string Time(DateTime utc) =>
        DateTime_(utc).ToString("HH:mm", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    public static string Relative(DateTime utc, DateTime nowUtc)
    {
        var span = nowUtc - System.DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} h ago";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} d ago";
        return DateTime(utc);
    }

    private static DateTime DateTime_(DateTime utc) =>
        System.DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

    public static string QuestionTypeLabel(string type) => type switch
    {
        "MultipleChoice" => "Multiple choice",
        "MultipleSelect" => "Multiple select",
        "TrueFalse" => "True / False",
        "FillInTheBlank" => "Fill in the blank",
        "Matching" => "Matching",
        "SentenceOrdering" => "Sentence ordering",
        "ShortAnswer" => "Short answer",
        "ReadingPassage" => "Reading passages",
        _ => type
    };

    public static string QuestionTypeIcon(string type) => type switch
    {
        "MultipleChoice" => "circle-dot",
        "MultipleSelect" => "square-check",
        "TrueFalse" => "toggle-left",
        "FillInTheBlank" => "text-cursor-input",
        "Matching" => "arrow-right-left",
        "SentenceOrdering" => "list-ordered",
        "ShortAnswer" => "file-text",
        "ReadingPassage" => "scroll-text",
        _ => "circle-help"
    };

    public static readonly string[] QuestionTypes =
        ["MultipleChoice", "MultipleSelect", "TrueFalse", "FillInTheBlank", "Matching", "SentenceOrdering", "ShortAnswer"];
}
