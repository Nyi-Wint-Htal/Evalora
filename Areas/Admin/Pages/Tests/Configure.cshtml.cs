using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Evalora.Areas.Admin.Pages.Tests;

[Authorize(Roles = "Admin,Teacher")]
public class ConfigureModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public ConfigureModel(EvaloraDbContext context)
    {
        _context = context;
    }

    private static readonly Dictionary<string, string> SupportedQuestionTypes = new()
    {
        ["MultipleChoice"] = "Multiple Choice",
        ["MultipleSelect"] = "Multiple Select",
        ["TrueFalse"] = "True / False",
        ["Matching"] = "Matching",
        ["SentenceOrdering"] = "Sentence Ordering",
        ["FillInTheBlank"] = "Fill in the Blank"
    };

    public Test? Test { get; private set; }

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
    public async Task<IActionResult> OnPostSaveAsync(int id)
    {
        Test = await LoadTestAsync(id);

        if (Test == null)
        {
            return NotFound();
        }

        if (Test.IsPublished)
        {
            return BadRequest("Published tests cannot be regenerated. Create a new draft instead.");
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
                    $"{config.DisplayName}: only {config.AvailableCount} active question(s) are available.");
            }

            if (config.MarksPerQuestion < 0.5m || config.MarksPerQuestion > 100m)
            {
                ModelState.AddModelError(string.Empty,
                    $"{config.DisplayName}: marks per question must be between 0.5 and 100.");
            }
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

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
            .Where(rule => rule.TestId == Test.Id &&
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

        Test.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] =
            "Assessment configuration saved. Review it before publishing.";

        return RedirectToPage("./Review", new { id = Test.Id });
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

        AvailableCounts = await _context.Questions
            .AsNoTracking()
            .Where(q =>
                q.IsActive &&
                q.SubjectId == Test.SubjectId &&
                q.LevelId == Test.LevelId)
            .GroupBy(q => q.QuestionType)
            .Select(group => new
            {
                QuestionType = group.Key,
                Count = group.Count()
            })
            .ToDictionaryAsync(
                item => item.QuestionType,
                item => item.Count);

        AvailableQuestionCount = AvailableCounts.Values.Sum();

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
