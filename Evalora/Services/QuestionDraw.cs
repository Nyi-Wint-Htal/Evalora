using Evalora.Data;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services;

/// <summary>
/// Picks the questions for one attempt (or an admin preview) from the bank,
/// following an assessment version's format rules.
/// <list type="bullet">
/// <item>A format rule per question type draws that many random standalone
/// questions (questions that are not part of a reading passage).</item>
/// <item>The <see cref="PassageRule"/> rule draws that many random reading
/// passages, each with all of its active questions in the passage's order.</item>
/// </list>
/// Standalone questions come first, then the passages.
/// </summary>
public class QuestionDraw
{
    /// <summary>Format-rule "question type" that counts reading passages instead of questions.</summary>
    public const string PassageRule = "ReadingPassage";

    private readonly EvaloraDbContext _db;

    public QuestionDraw(EvaloraDbContext db) => _db = db;

    public sealed record Drawn(Question Question, decimal Marks, Passage? Passage);

    public sealed record Result(List<Drawn> Items, string? Problem);

    /// <summary>How many usable passages there are, and their question counts.</summary>
    public sealed record PassageStats(int Count, int MinQuestions, int MaxQuestions)
    {
        /// <summary>Question count of each usable passage, smallest first.</summary>
        public IReadOnlyList<int> Sizes { get; init; } = [];
    }

    /// <summary>Active questions of a format, excluding passage questions.</summary>
    public IQueryable<Question> Standalone(int subjectId, int levelId) =>
        _db.Questions.Where(q => q.IsActive && q.PassageId == null &&
                                 q.SubjectId == subjectId && q.LevelId == levelId);

    /// <summary>Active passages that have at least one active question.</summary>
    public IQueryable<Passage> UsablePassages(int subjectId, int levelId) =>
        _db.Passages.Where(p => p.IsActive && p.SubjectId == subjectId && p.LevelId == levelId &&
                                p.Questions.Any(q => q.IsActive));

    public async Task<Dictionary<string, int>> StandaloneCountsAsync(int subjectId, int levelId) =>
        await Standalone(subjectId, levelId)
            .GroupBy(q => q.QuestionType)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

    public async Task<PassageStats> PassageStatsAsync(int subjectId, int levelId)
    {
        var sizes = await UsablePassages(subjectId, levelId)
            .Select(p => p.Questions.Count(q => q.IsActive))
            .ToListAsync();
        sizes.Sort();
        return sizes.Count == 0 ? new(0, 0, 0) : new(sizes.Count, sizes[0], sizes[^1]) { Sizes = sizes };
    }

    /// <summary>
    /// Range of question counts and total marks a student can get. Passages hold
    /// different numbers of questions, so with a passage rule the totals can vary.
    /// </summary>
    public sealed record Totals(int MinQuestions, int MaxQuestions, decimal MinMarks, decimal MaxMarks)
    {
        public bool Varies => MinQuestions != MaxQuestions || MinMarks != MaxMarks;
    }

    public async Task<Totals> TotalsAsync(int subjectId, int levelId, IReadOnlyCollection<TestFormatRule> rules)
    {
        var fixedRules = rules.Where(r => r.QuestionType != PassageRule && r.QuestionCount > 0).ToList();
        int minQ = fixedRules.Sum(r => r.QuestionCount), maxQ = minQ;
        decimal minM = fixedRules.Sum(r => r.QuestionCount * r.MarksPerQuestion), maxM = minM;

        var passageRule = rules.FirstOrDefault(r => r.QuestionType == PassageRule && r.QuestionCount > 0);
        if (passageRule != null)
        {
            var sizes = await UsablePassages(subjectId, levelId)
                .Select(p => p.Questions.Count(q => q.IsActive))
                .ToListAsync();
            sizes.Sort();
            var n = Math.Min(passageRule.QuestionCount, sizes.Count);
            var small = sizes.Take(n).Sum();
            var large = sizes.AsEnumerable().Reverse().Take(n).Sum();
            minQ += small; maxQ += large;
            minM += small * passageRule.MarksPerQuestion; maxM += large * passageRule.MarksPerQuestion;
        }
        return new Totals(minQ, maxQ, minM, maxM);
    }

    public async Task<Result> DrawAsync(int subjectId, int levelId, IEnumerable<TestFormatRule> rules)
    {
        var items = new List<Drawn>();
        string? problem = null;
        var ordered = rules.Where(r => r.QuestionCount > 0).ToList();

        foreach (var rule in ordered.Where(r => r.QuestionType != PassageRule).OrderBy(r => r.QuestionType))
        {
            var candidates = await Standalone(subjectId, levelId)
                .AsNoTracking()
                .Include(q => q.Options)
                .Include(q => q.AcceptedAnswers)
                .Where(q => q.QuestionType == rule.QuestionType)
                .ToListAsync();

            if (candidates.Count < rule.QuestionCount)
                problem ??= $"There are only {candidates.Count} active questions of type {UiFormatType(rule.QuestionType)}, " +
                            $"but the assessment needs {rule.QuestionCount}.";

            items.AddRange(candidates
                .OrderBy(_ => Guid.NewGuid())
                .Take(rule.QuestionCount)
                .Select(q => new Drawn(q, rule.MarksPerQuestion, null)));
        }

        foreach (var rule in ordered.Where(r => r.QuestionType == PassageRule))
        {
            var passageIds = await UsablePassages(subjectId, levelId).Select(p => p.Id).ToListAsync();
            if (passageIds.Count < rule.QuestionCount)
                problem ??= $"There are only {passageIds.Count} usable reading passages, but the assessment needs {rule.QuestionCount}.";

            var chosen = passageIds.OrderBy(_ => Guid.NewGuid()).Take(rule.QuestionCount).ToList();
            var passages = await _db.Passages.AsNoTracking()
                .Where(p => chosen.Contains(p.Id))
                .Include(p => p.Questions.Where(q => q.IsActive)).ThenInclude(q => q.Options)
                .Include(p => p.Questions.Where(q => q.IsActive)).ThenInclude(q => q.AcceptedAnswers)
                .AsSplitQuery()
                .ToListAsync();

            foreach (var passage in chosen.Select(id => passages.Single(p => p.Id == id)))
            {
                foreach (var q in passage.Questions.OrderBy(q => q.PassageOrder).ThenBy(q => q.Id))
                    items.Add(new Drawn(q, rule.MarksPerQuestion, passage));
            }
        }

        return new Result(items, problem);
    }

    private static string UiFormatType(string type) => Evalora.Ui.UiFormat.QuestionTypeLabel(type);
}
