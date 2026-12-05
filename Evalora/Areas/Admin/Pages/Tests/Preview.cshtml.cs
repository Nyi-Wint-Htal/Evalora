using Evalora.Services;
using System.Text.Json;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Tests;

[Authorize(Roles = "Admin")]
public class PreviewModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly QuestionDraw _draw;

    public PreviewModel(EvaloraDbContext context, QuestionDraw draw)
    {
        _context = context;
        _draw = draw;
    }

    public Test? Assessment { get; private set; }

    public List<PreviewQuestion> Questions { get; private set; } = new();

    public decimal TotalMarks => Questions.Sum(q => q.Marks);

    public string? WarningMessage { get; private set; }

    public class PreviewQuestion
    {
        public int Id { get; init; }
        public string QuestionText { get; init; } = string.Empty;
        public string QuestionType { get; init; } = string.Empty;
        public int SortOrder { get; init; }
        public decimal Marks { get; init; }
        public int? PassageGroup { get; init; }
        public string? PassageTitle { get; init; }
        public string? PassageText { get; init; }

        public List<PreviewOption> Options { get; init; } = new();
        public List<string> Items { get; init; } = new();
        public List<string> LeftItems { get; init; } = new();
        public List<string> RightItems { get; init; } = new();
    }

    public class PreviewOption
    {
        public string Text { get; init; } = string.Empty;
        public int DisplayOrder { get; init; }
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Assessment = await _context.Tests
            .AsNoTracking()
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .FirstOrDefaultAsync(t => t.Id == id);

        if (Assessment == null)
        {
            return NotFound();
        }

        var version = await _context.TestVersions
            .AsNoTracking()
            .Where(v => v.TestId == Assessment.Id)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();

        if (version == null)
        {
            WarningMessage =
                "This assessment has no saved version. Configure the assessment before previewing it.";

            return Page();
        }

        var rules = await _context.TestFormatRules
            .AsNoTracking()
            .Where(r =>
                r.TestId == Assessment.Id &&
                r.TestVersionId == version.Id)
            .OrderBy(r => r.QuestionType)
            .ToListAsync();

        if (rules.Count == 0)
        {
            WarningMessage =
                "No question-format rules were found for this assessment version.";

            return Page();
        }

        var draw = await _draw.DrawAsync(Assessment.SubjectId, Assessment.LevelId, rules);
        if (draw.Problem != null)
            WarningMessage = draw.Problem + " The preview may be incomplete.";

        var sortOrder = 1;
        foreach (var item in draw.Items)
        {
            var question = item.Question;
            var data = BuildStudentQuestionData(question);

            Questions.Add(new PreviewQuestion
            {
                // A temporary page-only ID. No database entity is created.
                Id = sortOrder,
                QuestionText = question.Text,
                QuestionType = question.QuestionType,
                SortOrder = sortOrder++,
                Marks = item.Marks,
                PassageGroup = item.Passage?.Id,
                PassageTitle = item.Passage?.Title,
                PassageText = item.Passage?.Text,

                Options = data.Options,
                Items = data.Items,
                LeftItems = data.LeftItems,
                RightItems = data.RightItems
            });
        }

        return Page();
    }

    private static (
        List<PreviewOption> Options,
        List<string> Items,
        List<string> LeftItems,
        List<string> RightItems)
        BuildStudentQuestionData(Question question)
    {
        var options = question.Options
            .OrderBy(o => o.DisplayOrder)
            .Select(o => new PreviewOption
            {
                Text = o.Text,
                DisplayOrder = o.DisplayOrder
            })
            .ToList();

        var items = new List<string>();
        var leftItems = new List<string>();
        var rightItems = new List<string>();

        if (question.QuestionType == "Matching")
        {
            using var document = JsonDocument.Parse(
                question.ConfigurationJson ?? "{}");

            if (document.RootElement.TryGetProperty(
                    "pairs", out var pairElement) &&
                pairElement.ValueKind == JsonValueKind.Array)
            {
                var pairs = pairElement.EnumerateArray().ToList();

                leftItems = pairs
                    .Where(pair => pair.TryGetProperty("left", out _))
                    .Select(pair =>
                        pair.GetProperty("left").GetString() ?? string.Empty)
                    .ToList();

                rightItems = pairs
                    .Where(pair => pair.TryGetProperty("right", out _))
                    .Select(pair =>
                        pair.GetProperty("right").GetString() ?? string.Empty)
                    .Concat(MatchingExtras.Read(document.RootElement))
                    .OrderBy(_ => Guid.NewGuid())
                    .ToList();
            }
        }
        else if (question.QuestionType == "SentenceOrdering")
        {
            using var document = JsonDocument.Parse(
                question.ConfigurationJson ?? "{}");

            if (document.RootElement.TryGetProperty(
                    "items", out var itemElement) &&
                itemElement.ValueKind == JsonValueKind.Array)
            {
                items = itemElement.EnumerateArray()
                    .Where(item =>
                        item.ValueKind == JsonValueKind.String)
                    .Select(item =>
                        item.GetString() ?? string.Empty)
                    .OrderBy(_ => Guid.NewGuid())
                    .ToList();
            }
        }

        return (options, items, leftItems, rightItems);
    }
}