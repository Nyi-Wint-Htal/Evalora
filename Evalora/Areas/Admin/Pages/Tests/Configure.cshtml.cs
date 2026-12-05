using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Evalora.Services;

namespace Evalora.Areas.Admin.Pages.Tests;

// Assessment authoring (create, configure, publish) is Admin-only.
[Authorize(Roles = "Admin")]
public class ConfigureModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly QuestionDraw _draw;

    public ConfigureModel(EvaloraDbContext context, QuestionDraw draw)
    {
        _context = context;
        _draw = draw;
    }

    /// <summary>Usable reading passages and how many questions they hold.</summary>
    public QuestionDraw.PassageStats Passages { get; private set; } = new(0, 0, 0);

    public string PassageSizesCsv => string.Join(",", Passages.Sizes);

    private static readonly Dictionary<string, string> SupportedQuestionTypes = new()
    {
        ["MultipleChoice"] = "Multiple Choice",
        ["MultipleSelect"] = "Multiple Select",
        ["TrueFalse"] = "True / False",
        ["Matching"] = "Matching",
        ["SentenceOrdering"] = "Sentence Ordering",
        ["FillInTheBlank"] = "Fill in the Blank",
        ["ShortAnswer"] = "Short Answer",
        [QuestionDraw.PassageRule] = "Reading passages"
    };

    public Test? Test { get; private set; }
    
    [BindProperty]
    public string EditTitle { get; set; } = string.Empty;

    [BindProperty]
    public string EditDescription { get; set; } = string.Empty;

    [BindProperty]
    public int? TimeLimitMinutes { get; set; }

    public int AvailableQuestionCount { get; private set; }

    public Dictionary<string, int> AvailableCounts { get; private set; } = new();

    public List<QuestionTypeConfiguration> QuestionConfigurations { get; private set; } = new();

    [BindProperty]
    public List<QuestionTypeConfiguration> Input { get; set; } = new();

    public int TotalQuestionsToGenerate =>
        Input.Sum(x => Math.Max(0, x.QuestionCount));

    public decimal TotalMarks =>
        Input.Sum(x => Math.Max(0, x.QuestionCount) * Math.Max(0, x.MarksPerQuestion));

    public class QuestionTypeConfiguration
    {
        public string QuestionType { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public int AvailableCount { get; set; }

        public int QuestionCount { get; set; }

        public decimal MarksPerQuestion { get; set; } = 1.0m;
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Test = await LoadTestAsync(id);

        if (Test == null)
        {
            return NotFound();
        }
        EditTitle = Test.Title;
        EditDescription = Test.Description ?? string.Empty;
        TimeLimitMinutes = Test.TimeLimitMinutes;

        await LoadAvailabilityAsync();

        var version = await _context.TestVersions
            .Where(v => v.TestId == Test.Id)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();

        var savedRules = version == null
            ? new List<TestFormatRule>()
            : await _context.TestFormatRules
                .Where(rule => rule.TestId == Test.Id &&
                               rule.TestVersionId == version.Id)
                .ToListAsync();

        Input = QuestionConfigurations
            .Select(config =>
            {
                var savedRule = savedRules.FirstOrDefault(
                    rule => rule.QuestionType == config.QuestionType);

                return new QuestionTypeConfiguration
                {
                    QuestionType = config.QuestionType,
                    DisplayName = config.DisplayName,
                    AvailableCount = config.AvailableCount,
                    QuestionCount = savedRule?.QuestionCount ?? 0,
                    MarksPerQuestion = savedRule?.MarksPerQuestion ?? 1.0m
                };
            })
            .ToList();

        return Page();
    }
    public async Task<IActionResult> OnPostUpdateDetailsAsync(int id)
    {
        Test = await LoadTestAsync(id);

        if (Test == null)
        {
            return NotFound();
        }

        EditTitle = EditTitle?.Trim() ?? string.Empty;
        EditDescription = EditDescription?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            ModelState.AddModelError(
                nameof(EditTitle),
                "Assessment title is required.");
        }
        else if (EditTitle.Length > 200)
        {
            ModelState.AddModelError(
                nameof(EditTitle),
                "Assessment title cannot exceed 200 characters.");
        }

        if (EditDescription.Length > 2000)
        {
            ModelState.AddModelError(
                nameof(EditDescription),
                "Description cannot exceed 2000 characters.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAvailabilityAsync();
            return Page();
        }

        Test.Title = EditTitle;
        Test.Description = EditDescription;
        Test.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = "Assessment details updated successfully.";

        return RedirectToPage("./Configure", new { id });
    }

    public async Task<IActionResult> OnPostSaveAsync(int id)
    {
        Test = await LoadTestAsync(id);

        if (Test == null)
        {
            return NotFound();
        }

        // This form saves question configuration, not assessment details.
        // Preserve the saved title and description when the form is submitted.
        EditTitle = Test.Title;
        EditDescription = Test.Description ?? string.Empty;

        // These properties are not submitted by the configuration form.
        // Remove their binding-validation errors so they do not block saving.
        ModelState.Remove(nameof(EditTitle));
        ModelState.Remove(nameof(EditDescription));
        if (Test.IsPublished)
        {
            TempData["ErrorMessage"] =
                "The question configuration of a published assessment cannot be changed. " +
                "Your existing student results have been preserved.";

            return RedirectToPage("./Configure", new { id });
        }

        await LoadAvailabilityAsync();

        // Accept only the six supported question types and rebuild all
        // display/availability values from the database.
        var submitted = Input
            .GroupBy(x => x.QuestionType)
            .ToDictionary(g => g.Key, g => g.First());

        Input = QuestionConfigurations
            .Select(config =>
            {
                submitted.TryGetValue(config.QuestionType, out var posted);

                return new QuestionTypeConfiguration
                {
                    QuestionType = config.QuestionType,
                    DisplayName = config.DisplayName,
                    AvailableCount = config.AvailableCount,
                    QuestionCount = posted?.QuestionCount ?? 0,
                    MarksPerQuestion = posted?.MarksPerQuestion ?? 1.0m
                };
            })
            .ToList();

        if (Input.Sum(x => x.QuestionCount) <= 0)
        {
            ModelState.AddModelError(string.Empty, "Select at least one question.");
        }

        if (TimeLimitMinutes.HasValue &&
            (TimeLimitMinutes.Value < 1 || TimeLimitMinutes.Value > 1440))
        {
            ModelState.AddModelError(
                nameof(TimeLimitMinutes),
                "Time limit must be between 1 and 1440 minutes, or left blank for no limit.");
        }

        foreach (var config in Input)
        {
            if (config.QuestionCount < 0)
            {
                ModelState.AddModelError(string.Empty,
                    $"{config.DisplayName}: question count cannot be negative.");
            }

            if (config.QuestionCount > config.AvailableCount)
            {
                ModelState.AddModelError(string.Empty,
                    config.QuestionType == QuestionDraw.PassageRule
                        ? $"{config.DisplayName}: only {config.AvailableCount} passage(s) with active questions are available."
                        : $"{config.DisplayName}: only {config.AvailableCount} active question(s) are available.");
            }

            if (config.QuestionCount > 0 &&
                (config.MarksPerQuestion < 0.5m ||
                 config.MarksPerQuestion > 100m ||
                 config.MarksPerQuestion * 2 !=
                 decimal.Truncate(config.MarksPerQuestion * 2)))
            {
                ModelState.AddModelError(
                    string.Empty,
                    $"{config.DisplayName}: marks must be between 0.5 and 100, in increments of 0.5.");
            }
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            var version = await _context.TestVersions
                .Where(v => v.TestId == Test.Id)
                .OrderByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync();

            if (version == null)
            {
                version = new TestVersion
                {
                    TestId = Test.Id,
                    VersionNumber = 1,
                    Title = Test.Title,
                    Description = Test.Description
                };

                _context.TestVersions.Add(version);
                await _context.SaveChangesAsync();
            }

            var existingRules = await _context.TestFormatRules
                .Where(rule =>
                    rule.TestId == Test.Id &&
                    rule.TestVersionId == version.Id)
                .ToListAsync();

            _context.TestFormatRules.RemoveRange(existingRules);

            foreach (var config in Input.Where(x => x.QuestionCount > 0))
            {
                _context.TestFormatRules.Add(new TestFormatRule
                {
                    TestId = Test.Id,
                    TestVersionId = version.Id,
                    QuestionType = config.QuestionType,
                    QuestionCount = config.QuestionCount,
                    MarksPerQuestion = config.MarksPerQuestion
                });
            }

            Test.TimeLimitMinutes = TimeLimitMinutes;
            Test.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            TempData["SuccessMessage"] =
                "Assessment configuration saved. Review it before publishing.";

            return RedirectToPage("./Review", new { id = Test.Id });
        }
        catch (DbUpdateException)
        {
            _context.ChangeTracker.Clear();

            TempData["ErrorMessage"] =
                "The assessment configuration could not be saved. " +
                "Please check your entries and try again. " +
                "Existing student results have been preserved.";

            return RedirectToPage("./Configure", new { id });
        }
    }

    private Task<Test?> LoadTestAsync(int id)
    {
        var query = _context.Tests
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .Where(t => t.Id == id);

        // Admins can access any assessment.
        // Teachers can access only assessments they created.
        if (User.IsInRole("Teacher") && !User.IsInRole("Admin"))
        {
            var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(teacherId))
            {
                return Task.FromResult<Test?>(null);
            }

            query = query.Where(t => t.CreatedByUserId == teacherId);
        }

        return query.FirstOrDefaultAsync();
    }
    private async Task LoadAvailabilityAsync()
    {
        if (Test == null)
        {
            return;
        }

        // Passage questions are drawn with their passage, not by format.
        AvailableCounts = await _draw.StandaloneCountsAsync(Test.SubjectId, Test.LevelId);
        Passages = await _draw.PassageStatsAsync(Test.SubjectId, Test.LevelId);
        AvailableQuestionCount = AvailableCounts.Values.Sum() + Passages.Count;
        AvailableCounts[QuestionDraw.PassageRule] = Passages.Count;

        QuestionConfigurations = SupportedQuestionTypes
            .Select(type => new QuestionTypeConfiguration
            {
                QuestionType = type.Key,
                DisplayName = type.Value,
                AvailableCount = AvailableCounts.GetValueOrDefault(type.Key),
                QuestionCount = 0,
                MarksPerQuestion = 1.0m
            })
            .ToList();
    }
}
