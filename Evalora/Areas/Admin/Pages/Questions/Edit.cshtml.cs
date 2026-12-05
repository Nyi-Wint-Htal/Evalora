using System.Security.Claims;
using Evalora.Services;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Evalora.Areas.Admin.Pages.Questions;

[Authorize(Roles = "Admin")]
public class EditModel : PageModel, Evalora.Ui.IQuestionForm
{
    private readonly EvaloraDbContext _context;
    private readonly QuestionDeletion _deletion;
    private readonly PassageService _passages;

    public EditModel(EvaloraDbContext context, QuestionDeletion deletion, PassageService passages)
    {
        _context = context;
        _deletion = deletion;
        _passages = passages;
    }

    public List<Evalora.Ui.PassageOption> Passages { get; private set; } = new();

    /// <summary>Why this question cannot be deleted now, or null when it can.</summary>
    public string? DeleteBlocker { get; private set; }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var result = await _deletion.DeleteAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "");
        TempData[result.Deleted ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return result.Deleted ? RedirectToPage("./Index") : RedirectToPage(new { id });
    }

    [BindProperty]
    public QuestionInput Input { get; set; } = new();

    Evalora.Ui.IQuestionInput Evalora.Ui.IQuestionForm.Input => Input;

    public List<SelectListItem> Subjects { get; private set; } = new();
    public List<SelectListItem> Levels { get; private set; } = new();

    public class QuestionInput : Evalora.Ui.IQuestionInput
    {
        public int Id { get; set; }
        public int SubjectId { get; set; }
        public int LevelId { get; set; }
        public string Text { get; set; } = string.Empty;
        public string QuestionType { get; set; } = "MultipleChoice";
        public bool IsActive { get; set; } = true;

        public List<string> OptionTexts { get; set; } =
            new() { "", "", "", "" };

        public int? CorrectOptionIndex { get; set; }
        public List<int> CorrectOptionIndices { get; set; } = new();

        public List<string> AcceptedAnswers { get; set; } =
            new() { "", "", "" };

        public List<string> MatchingLeftItems { get; set; } =
            new() { "", "", "", "" };

        public List<string> MatchingRightItems { get; set; } =
            new() { "", "", "", "" };

        public List<string> MatchingExtraItems { get; set; } = new();

        public List<string> OrderingItems { get; set; } =
            new() { "", "", "", "" };

        // Short answer: optional model answer / marking notes for teachers
        public string? ShortAnswerGuide { get; set; }

        // Optional shared reading passage
        public int? PassageId { get; set; }
    }

    private static readonly string[] SupportedQuestionTypes =
    {
        "MultipleChoice",
        "MultipleSelect",
        "TrueFalse",
        "Matching",
        "SentenceOrdering",
        "FillInTheBlank",
        "ShortAnswer"
    };

    public async Task<IActionResult> OnGetAsync(int id)
    {
        await LoadDropdownsAsync();
        DeleteBlocker = await _deletion.BlockerAsync(id);

        var question = await _context.Questions
            .AsNoTracking()
            .Include(q => q.Options)
            .Include(q => q.AcceptedAnswers)
            .FirstOrDefaultAsync(q => q.Id == id);

        if (question == null)
        {
            return NotFound();
        }

        Input.Id = question.Id;
        Input.SubjectId = question.SubjectId;
        Input.LevelId = question.LevelId;
        Input.Text = question.Text;
        Input.PassageId = question.PassageId;
        Input.QuestionType = question.QuestionType;
        Input.IsActive = question.IsActive;

        var options = question.Options
            .OrderBy(o => o.DisplayOrder)
            .ToList();

        Input.OptionTexts = options
            .Select(o => o.Text)
            .ToList();

        if (Input.OptionTexts.Count < 4)
        {
            Input.OptionTexts.AddRange(
                Enumerable.Repeat(
                    string.Empty,
                    4 - Input.OptionTexts.Count));
        }

        var acceptedAnswers = question.AcceptedAnswers
            .Select(a => a.AnswerText)
            .ToList();

        switch (question.QuestionType)
        {
            case "MultipleChoice":
            case "TrueFalse":
            {
                var correctAnswer = acceptedAnswers.FirstOrDefault();

                Input.CorrectOptionIndex = correctAnswer == null
                    ? null
                    : options.FindIndex(o =>
                        string.Equals(
                            o.Text,
                            correctAnswer,
                            StringComparison.OrdinalIgnoreCase));

                break;
            }

            case "MultipleSelect":
            {
                foreach (var answer in acceptedAnswers)
                {
                    var index = options.FindIndex(o =>
                        string.Equals(
                            o.Text,
                            answer,
                            StringComparison.OrdinalIgnoreCase));

                    if (index >= 0)
                    {
                        Input.CorrectOptionIndices.Add(index);
                    }
                }

                break;
            }

            case "FillInTheBlank":
                Input.AcceptedAnswers = acceptedAnswers;

                if (Input.AcceptedAnswers.Count < 3)
                {
                    Input.AcceptedAnswers.AddRange(
                        Enumerable.Repeat(
                            string.Empty,
                            3 - Input.AcceptedAnswers.Count));
                }

                break;

            case "Matching":
            {
                if (!string.IsNullOrWhiteSpace(question.ConfigurationJson))
                {
                    using var document = JsonDocument.Parse(
                        question.ConfigurationJson);

                    if (document.RootElement.TryGetProperty(
                            "pairs", out var pairs))
                    {
                        Input.MatchingLeftItems.Clear();
                        Input.MatchingRightItems.Clear();

                        foreach (var pair in pairs.EnumerateArray())
                        {
                            Input.MatchingLeftItems.Add(
                                pair.GetProperty("left").GetString() ?? "");

                            Input.MatchingRightItems.Add(
                                pair.GetProperty("right").GetString() ?? "");
                        }
                    }
                }

                Input.MatchingExtraItems = MatchingExtras.Read(question.ConfigurationJson);

                EnsureMinimumRows(
                    Input.MatchingLeftItems,
                    Input.MatchingRightItems);

                break;
            }

            case "ShortAnswer":
                Input.ShortAnswerGuide = ShortAnswer.ReadGuide(question.ConfigurationJson);
                break;

            case "SentenceOrdering":
            {
                if (!string.IsNullOrWhiteSpace(question.ConfigurationJson))
                {
                    using var document = JsonDocument.Parse(
                        question.ConfigurationJson);

                    if (document.RootElement.TryGetProperty(
                            "items", out var items))
                    {
                        Input.OrderingItems = items
                            .EnumerateArray()
                            .Select(item => item.GetString() ?? "")
                            .ToList();
                    }
                }

                if (Input.OrderingItems.Count < 4)
                {
                    Input.OrderingItems.AddRange(
                        Enumerable.Repeat(
                            string.Empty,
                            4 - Input.OrderingItems.Count));
                }

                break;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadDropdownsAsync();

        Input.OptionTexts ??= new();
        Input.CorrectOptionIndices ??= new();
        Input.AcceptedAnswers ??= new();
        Input.MatchingLeftItems ??= new();
        Input.MatchingRightItems ??= new();
        Input.MatchingExtraItems ??= new();
        Input.OrderingItems ??= new();

        if (!SupportedQuestionTypes.Contains(Input.QuestionType))
        {
            ModelState.AddModelError(
                "Input.QuestionType",
                "Please select a valid question type.");

            return Page();
        }

        // A passage question takes its passage's subject and level.
        if (Input.PassageId is int chosenPassage)
        {
            var passage = await _context.Passages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == chosenPassage);
            if (passage == null)
                ModelState.AddModelError("Input.PassageId", "Choose a reading passage from the list, or none.");
            else
            {
                Input.SubjectId = passage.SubjectId;
                Input.LevelId = passage.LevelId;
            }
        }

        if (string.IsNullOrWhiteSpace(Input.Text))
        {
            ModelState.AddModelError(
                "Input.Text",
                "Please enter the question text.");
        }

        if ((Input.Text ?? "").Length > Evalora.Ui.QuestionTextLayout.MaxLength)
        {
            ModelState.AddModelError("Input.Text", $"Question text can be up to {Evalora.Ui.QuestionTextLayout.MaxLength:N0} characters.");
        }

        var question = await _context.Questions
            .Include(q => q.Options)
            .Include(q => q.AcceptedAnswers)
            .FirstOrDefaultAsync(q => q.Id == Input.Id);

        if (question == null)
        {
            return NotFound();
        }

        if (!await _context.Subjects.AnyAsync(
                s => s.Id == Input.SubjectId && s.IsActive))
        {
            ModelState.AddModelError(
                "Input.SubjectId",
                "Please select an active subject.");
        }

        if (!await _context.Levels.AnyAsync(
                l => l.Id == Input.LevelId && l.IsActive))
        {
            ModelState.AddModelError(
                "Input.LevelId",
                "Please select an active level.");
        }

        ValidateInput();

        if (!ModelState.IsValid)
        {
            return Page();
        }

        question.SubjectId = Input.SubjectId;
        question.LevelId = Input.LevelId;
        if (question.PassageId != Input.PassageId)
        {
            // Moved into (or between) passages: it goes last in its new passage.
            question.PassageOrder = Input.PassageId is int pid ? await _passages.NextOrderAsync(pid) : 0;
            question.PassageId = Input.PassageId;
        }
        question.Text = Evalora.Ui.QuestionTextLayout.Normalize(Input.Text);
        question.QuestionType = Input.QuestionType;
        question.IsActive = Input.IsActive;
        question.UpdatedAt = DateTime.UtcNow;

        // Explicitly delete existing child records before replacing them.
        _context.QuestionOptions.RemoveRange(question.Options);
        _context.QuestionAcceptedAnswers.RemoveRange(question.AcceptedAnswers);

        question.ConfigurationJson = null;

        ConfigureQuestion(question);

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = "Question updated successfully.";

        return question.PassageId is int passageOf
            ? RedirectToPage("/Passages/Edit", new { area = "Admin", id = passageOf })
            : RedirectToPage("/Questions/Index", new { area = "Admin" });
    }

    private async Task LoadDropdownsAsync()
    {
        Passages = await _passages.OptionsAsync();
        Subjects = await _context.Subjects
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new SelectListItem
            {
                Value = s.Id.ToString(),
                Text = s.Name
            })
            .ToListAsync();

        Levels = await _context.Levels
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.Name)
            .Select(l => new SelectListItem
            {
                Value = l.Id.ToString(),
                Text = l.Name
            })
            .ToListAsync();
    }

    private void ValidateInput()
    {
        switch (Input.QuestionType)
        {
            case "MultipleChoice":
            case "MultipleSelect":
            {
                var options = Input.OptionTexts
                    .Select((text, index) => new
                    {
                        Index = index,
                        Text = text?.Trim() ?? ""
                    })
                    .Where(o => !string.IsNullOrWhiteSpace(o.Text))
                    .ToList();

                if (options.Count < 2)
                {
                    ModelState.AddModelError(
                        "Input.OptionTexts",
                        "At least two options are required.");
                }

                if (options.Select(o => o.Text)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count()
                    != options.Count)
                {
                    ModelState.AddModelError(
                        "Input.OptionTexts",
                        "Answer options must be unique.");
                }

                var validIndices = options
                    .Select(o => o.Index)
                    .ToHashSet();

                if (Input.QuestionType == "MultipleChoice")
                {
                    if (Input.CorrectOptionIndex is not int index ||
                        !validIndices.Contains(index))
                    {
                        ModelState.AddModelError(
                            "Input.CorrectOptionIndex",
                            "Select a valid correct answer.");
                    }
                }
                else if (Input.CorrectOptionIndices.Count == 0 ||
                         Input.CorrectOptionIndices.Any(
                             index => !validIndices.Contains(index)))
                {
                    ModelState.AddModelError(
                        "Input.CorrectOptionIndices",
                        "Select valid correct answers.");
                }

                break;
            }

            case "TrueFalse":
                if (Input.CorrectOptionIndex is not (0 or 1))
                {
                    ModelState.AddModelError(
                        "Input.CorrectOptionIndex",
                        "Select True or False as the correct answer.");
                }

                break;

            case "FillInTheBlank":
                if (!Input.AcceptedAnswers.Any(
                        a => !string.IsNullOrWhiteSpace(a)))
                {
                    ModelState.AddModelError(
                        "Input.AcceptedAnswers",
                        "Enter at least one accepted answer.");
                }

                break;

            case "Matching":
                if (Input.MatchingLeftItems.Count !=
                    Input.MatchingRightItems.Count ||
                    Input.MatchingLeftItems.Count < 2)
                {
                    ModelState.AddModelError(
                        "Input.MatchingLeftItems",
                        "Provide at least two complete matching pairs.");
                }
                else
                {
                    for (var i = 0; i < Input.MatchingLeftItems.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(Input.MatchingLeftItems[i]) ||
                            string.IsNullOrWhiteSpace(Input.MatchingRightItems[i]))
                        {
                            ModelState.AddModelError(
                                "Input.MatchingLeftItems",
                                $"Complete both fields for pair {i + 1}.");
                        }
                    }

                    var rightItems = Input.MatchingRightItems
                        .Select(x => x.Trim())
                        .ToList();

                    if (rightItems.Distinct(
                            StringComparer.OrdinalIgnoreCase).Count()
                        != rightItems.Count)
                    {
                        ModelState.AddModelError(
                            "Input.MatchingRightItems",
                            "Matching answers must be unique.");
                    }

                    if (MatchingExtras.Problem(MatchingExtras.Clean(Input.MatchingExtraItems), rightItems) is string extraProblem)
                    {
                        ModelState.AddModelError("Input.MatchingExtraItems", extraProblem);
                    }
                }

                break;

            case "ShortAnswer":
                if ((Input.ShortAnswerGuide ?? "").Length > ShortAnswer.GuideMaxLength)
                    ModelState.AddModelError("Input.ShortAnswerGuide", $"The marking guide can be up to {ShortAnswer.GuideMaxLength:N0} characters.");
                break;

            case "SentenceOrdering":
                if (Input.OrderingItems.Count < 2 ||
                    Input.OrderingItems.Any(
                        string.IsNullOrWhiteSpace))
                {
                    ModelState.AddModelError(
                        "Input.OrderingItems",
                        "Provide at least two complete ordering items.");
                }

                break;
        }
    }

    private void ConfigureQuestion(Question question)
    {
        switch (Input.QuestionType)
        {
            case "MultipleChoice":
            case "MultipleSelect":
            {
                var options = Input.OptionTexts
                    .Select((text, index) => new
                    {
                        OriginalIndex = index,
                        Text = text?.Trim() ?? ""
                    })
                    .Where(o => !string.IsNullOrWhiteSpace(o.Text))
                    .ToList();

                foreach (var option in options)
                {
                    question.Options.Add(new QuestionOption
                    {
                        Text = option.Text,
                        DisplayOrder = question.Options.Count + 1
                    });
                }

                var correctIndices = Input.QuestionType == "MultipleChoice"
                    ? new List<int?> { Input.CorrectOptionIndex }
                    : Input.CorrectOptionIndices
                        .Distinct()
                        .Select(index => (int?)index)
                        .ToList();

                foreach (var correctIndex in correctIndices)
                {
                    var correctOption = options.FirstOrDefault(
                        o => o.OriginalIndex == correctIndex);

                    if (correctOption != null)
                    {
                        question.AcceptedAnswers.Add(
                            new QuestionAcceptedAnswer
                            {
                                AnswerText = correctOption.Text
                            });
                    }
                }

                break;
            }

            case "TrueFalse":
                question.Options.Add(new QuestionOption
                {
                    Text = "True",
                    DisplayOrder = 1
                });

                question.Options.Add(new QuestionOption
                {
                    Text = "False",
                    DisplayOrder = 2
                });

                question.AcceptedAnswers.Add(
                    new QuestionAcceptedAnswer
                    {
                        AnswerText = Input.CorrectOptionIndex == 0
                            ? "True"
                            : "False"
                    });

                break;

            case "FillInTheBlank":
                foreach (var answer in Input.AcceptedAnswers
                             .Select(a => a?.Trim() ?? "")
                             .Where(a => !string.IsNullOrWhiteSpace(a))
                             .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    question.AcceptedAnswers.Add(
                        new QuestionAcceptedAnswer
                        {
                            AnswerText = answer
                        });
                }

                break;

            case "Matching":
                var pairs = Input.MatchingLeftItems
                    .Select((left, index) => new
                    {
                        left = left.Trim(),
                        right = Input.MatchingRightItems[index].Trim()
                    })
                    .ToList();

                var extras = MatchingExtras.Clean(Input.MatchingExtraItems);
                question.ConfigurationJson =
                    JsonSerializer.Serialize(new { pairs, extras });

                break;

            case "ShortAnswer":
                question.ConfigurationJson = ShortAnswer.Configuration(Input.ShortAnswerGuide);
                break;

            case "SentenceOrdering":
                var items = Input.OrderingItems
                    .Select(item => item.Trim())
                    .ToList();

                question.ConfigurationJson =
                    JsonSerializer.Serialize(new { items });

                break;
        }
    }

    private static void EnsureMinimumRows(
        List<string> leftItems,
        List<string> rightItems)
    {
        while (leftItems.Count < 4)
        {
            leftItems.Add(string.Empty);
        }

        while (rightItems.Count < 4)
        {
            rightItems.Add(string.Empty);
        }
    }
}
