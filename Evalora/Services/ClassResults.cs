using Evalora.Services.Teaching;

namespace Evalora.Services;

/// <summary>
/// Shared results arithmetic for the teacher and admin results pages, the
/// class pages and CSV exports, so every view computes statistics the same
/// way: percentage = Score / MaxScore × 100 per attempt, from the stored
/// (effective) score.
/// </summary>
public static class ClassResults
{
    /// <summary>Filter value for attempts made before class codes existed.</summary>
    public const string Unassigned = "none";
    public const string UnassignedLabel = "Unassigned (before class codes)";

    public sealed record Row(
        int AttemptId, string StudentName, string StudentEmail,
        int? ClassId, string? ClassName, string? Assessment,
        decimal Score, decimal MaxScore, DateTime SubmittedAt, bool ScoreSharingConsent)
    {
        public decimal Percentage => MaxScore > 0 ? Math.Round(Score / MaxScore * 100m, 2) : 0m;
        public string ClassLabel => ClassName ?? UnassignedLabel;
    }

    public sealed record Stats(int Count, decimal? Average, decimal? Median, decimal? Highest, decimal? Lowest, decimal? AverageScore, decimal? AverageMaxScore)
    {
        public static Stats Of(IReadOnlyCollection<Row> rows)
        {
            if (rows.Count == 0) return new Stats(0, null, null, null, null, null, null);
            var p = rows.Select(r => r.Percentage).Order().ToList();
            var mid = p.Count / 2;
            var median = p.Count % 2 == 1 ? p[mid] : Math.Round((p[mid - 1] + p[mid]) / 2m, 2);
            return new Stats(rows.Count, Math.Round(p.Average(), 2), median, p[^1], p[0],
                Math.Round(rows.Average(r => r.Score), 2), Math.Round(rows.Average(r => r.MaxScore), 2));
        }
    }

    public sealed record ClassGroup(string Key, string Label, bool IsUnassigned, Stats Stats);

    /// <summary>One group per class that has submissions (by class name), then Unassigned last.</summary>
    public static List<ClassGroup> Group(IEnumerable<Row> rows) =>
        rows.GroupBy(r => r.ClassId)
            .Select(g => new ClassGroup(
                g.Key?.ToString() ?? Unassigned,
                g.First().ClassLabel,
                g.Key is null,
                Stats.Of(g.ToList())))
            .OrderBy(g => g.IsUnassigned).ThenBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Applies a class filter value: null/"" = all, "none" = unassigned, else a class id.</summary>
    public static IEnumerable<Row> Filter(IEnumerable<Row> rows, string? classFilter) =>
        classFilter switch
        {
            null or "" => rows,
            Unassigned => rows.Where(r => r.ClassId is null),
            _ when int.TryParse(classFilter, out var id) => rows.Where(r => r.ClassId == id),
            _ => rows
        };

    /// <summary>CSV (UTF-8 with BOM, formula injection neutralised) of submissions.</summary>
    public static byte[] ToCsv(IEnumerable<Row> rows, bool includeAssessment)
    {
        var lines = new List<IEnumerable<object?>>();
        var head = new List<object?> { "Student", "Email", "Class" };
        if (includeAssessment) head.Add("Assessment");
        head.AddRange(["Score", "Max score", "Percent", "Submitted (UTC)", "Score sharing"]);
        lines.Add(head);
        foreach (var r in rows.OrderBy(r => r.ClassLabel).ThenBy(r => r.StudentName))
        {
            var line = new List<object?> { r.StudentName, r.StudentEmail, r.ClassLabel };
            if (includeAssessment) line.Add(r.Assessment);
            line.AddRange([r.Score, r.MaxScore, r.Percentage, r.SubmittedAt.ToString("yyyy-MM-dd HH:mm"), r.ScoreSharingConsent ? "Consented" : "Private"]);
            lines.Add(line);
        }
        return AttendanceReportService.ToCsv(lines);
    }

    /// <summary>"-unassigned", "-class-name" or "" for a CSV file name.</summary>
    public static string FileSuffix(string? classFilter, string? classLabel) =>
        classFilter == Unassigned ? "-unassigned" : classLabel is null ? "" : "-" + Slug(classLabel);

    /// <summary>Safe file-name part: letters, digits and dashes only.</summary>
    public static string Slug(string text)
    {
        var s = new string(text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
        while (s.Contains("--")) s = s.Replace("--", "-");
        s = s.Trim('-');
        return s.Length == 0 ? "results" : s.Length > 40 ? s[..40].Trim('-') : s;
    }
}

/// <summary>View model for the shared _ClassStatsTable partial.</summary>
public sealed record ClassStatsTable(string Caption, string GroupHeading, IReadOnlyList<ClassStatsTable.Line> Rows)
{
    public sealed record Line(string Label, ClassResults.Stats Stats, string? Href = null, bool Selected = false, bool Muted = false);
}
