using Evalora.Services;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Questions;

[Authorize(Roles = "Admin")]
public class CreateModel : PageModel, Evalora.Ui.IQuestionForm
{
    private readonly EvaloraDbContext _context;

    private readonly PassageService _passages;

    public CreateModel(EvaloraDbContext context, PassageService passages)
    {
        _context = context;
        _passages = passages;
    }

    public List<Evalora.Ui.PassageOption> Passages { get; private set; } = new();

    /// <summary>
    /// A passage question takes its passage's subject and level. Returns false
    /// (with a model error) when the chosen passage doesn't exist.
    /// </summary>
    private async Task<bool> ApplyPassageAsync()
    {
        if (Input.PassageId is not int passageId) return true;
        var passage = await _context.Passages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == passageId);
        if (passage == null)
        {
            ModelState.AddModelError("Input.PassageId", "Choose a reading passage from the list, or none.");
            return false;
        }
        Input.SubjectId = passage.SubjectId;
        Input.LevelId = passage.LevelId;
        return true;
    }

    [BindProperty]
    public QuestionInput Input { get; set; } = new();

    Evalora.Ui.IQuestionInput Evalora.Ui.IQuestionForm.Input => Input;

    public List<SelectListItem> Subjects { get; private set; } = new();
    public List<SelectListItem> Levels { get; private set; } = new();

    public class QuestionInput : Evalora.Ui.IQuestionInput
    {
        public int SubjectId { get; set; }
        public int LevelId { get; set; }

        public string Text { get; set; } = string.Empty;

        public string QuestionType { get; set; } = "MultipleChoice";

        public bool IsActive { get; set; } = true;

        // Multiple Choice, Multiple Select, and True/False
        public List<string> OptionTexts { get; set; } = new()
        {
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty
        };

        // Multiple Choice and True/False
        public int? CorrectOptionIndex { get; set; }

        // Multiple Select
        public List<int> CorrectOptionIndices { get; set; } = new();

        // Fill in the Blank
        public List<string> AcceptedAnswers { get; set; } = new()
        {
            string.Empty,
            string.Empty,
            string.Empty
        };

        // Matching: each row represents one correct pair
        public List<string> MatchingLeftItems { get; set; } = new()
        {
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty
        };

        public List<string> MatchingRightItems { get; set; } = new()
        {
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty
        };

        // Matching: extra answers that match no item (decoys)
        public List<string> MatchingExtraItems { get; set; } = new();

        // Sentence Ordering: enter the items in the correct order
        public List<string> OrderingItems { get; set; } = new()
        {
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty
        };

        // Short answer: optional model answer / marking notes for teachers
        public string? ShortAnswerGuide { get; set; }

        // Optional shared reading passage
        public int? PassageId { get; set; }

        // Retain the existing configuration property
        public string? ConfigurationJson { get; set; }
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

    public async Task OnGetAsync(int? passageId)
    {
        // "Add question" on a passage page opens the editor with that passage chosen.
        Input.PassageId = passageId;
        if (!await ApplyPassageAsync()) Input.PassageId = null;
        ModelState.Clear();
        await LoadDropdownsAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadDropdownsAsync();
        await ApplyPassageAsync();

        if (!SupportedQuestionTypes.Contains(Input.QuestionType))
        {
            ModelState.AddModelError(
                "Input.QuestionType",
                "Please select a valid question type.");
        }
        else
        {
            ValidateQuestionInput();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var subjectExists = await _context.Subjects
            .AnyAsync(s => s.Id == Input.SubjectId && s.IsActive);

        var levelExists = await _context.Levels
            .AnyAsync(l => l.Id == Input.LevelId && l.IsActive);

        if (!subjectExists)
        {
            ModelState.AddModelError(
                "Input.SubjectId",
                "Please select an active subject.");
        }

        if (!levelExists)
        {
            ModelState.AddModelError(
                "Input.LevelId",
                "Please select an active level.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var question = new Question
        {
            SubjectId = Input.SubjectId,
            LevelId = Input.LevelId,
            Text = Evalora.Ui.QuestionTextLayout.Normalize(Input.Text),
            QuestionType = Input.QuestionType,
            ConfigurationJson = Input.ConfigurationJson,
            IsActive = Input.IsActive,
            PassageId = Input.PassageId,
            PassageOrder = Input.PassageId is int pid ? await _passages.NextOrderAsync(pid) : 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        ConfigureQuestion(question);

        _context.Questions.Add(question);
        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = "Question created successfully.";

        if (question.PassageId is int passageOf)
            return RedirectToPage("/Passages/Edit", new { area = "Admin", id = passageOf });

        return RedirectToPage("/Questions/Index", new { area = "Admin" });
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
    
private void ValidateQuestionInput()
{
    // Protect against missing collections from submitted form data.
    Input.OptionTexts ??= new List<string>();
    Input.CorrectOptionIndices ??= new List<int>();
    Input.AcceptedAnswers ??= new List<string>();
    Input.MatchingExtraItems ??= new List<string>();
    Input.MatchingLeftItems ??= new List<string>();
    Input.MatchingRightItems ??= new List<string>();
    Input.OrderingItems ??= new List<string>();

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

    switch (Input.QuestionType)
    {
        case "MultipleChoice":
        case "MultipleSelect":
        {
            var options = Input.OptionTexts
                .Select((text, index) => new
                {
                    Index = index,
                    Text = text?.Trim() ?? string.Empty
                })
                .Where(option => !string.IsNullOrWhiteSpace(option.Text))
                .ToList();

            if (options.Count < 2)
            {
                ModelState.AddModelError(
                    "Input.OptionTexts",
                    "At least two non-empty options are required.");
            }

            if (options.Select(option => option.Text)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != options.Count)
            {
                ModelState.AddModelError(
                    "Input.OptionTexts",
                    "Answer options must be unique.");
            }

            if (Input.QuestionType == "MultipleChoice")
            {
                if (Input.CorrectOptionIndex is not int correctIndex ||
                    !options.Any(option => option.Index == correctIndex))
                {
                    ModelState.AddModelError(
                        "Input.CorrectOptionIndex",
                        "Select a valid correct answer.");
                }
            }
            else
            {
                var validIndices = options
                    .Select(option => option.Index)
                    .ToHashSet();

                if (Input.CorrectOptionIndices.Count == 0)
                {
                    ModelState.AddModelError(
                        "Input.CorrectOptionIndices",
                        "Select at least one correct answer.");
                }
                else if (Input.CorrectOptionIndices.Any(
                             index => !validIndices.Contains(index)))
                {
                    ModelState.AddModelError(
                        "Input.CorrectOptionIndices",
                        "Every selected correct answer must have a non-empty option.");
                }
            }

            break;
        }

        case "TrueFalse":
        {
            if (Input.CorrectOptionIndex is not (0 or 1))
            {
                ModelState.AddModelError(
                    "Input.CorrectOptionIndex",
                    "Select True or False as the correct answer.");
            }

            break;
        }

        case "FillInTheBlank":
        {
            var answers = Input.AcceptedAnswers
                .Select(answer => answer?.Trim() ?? string.Empty)
                .Where(answer => !string.IsNullOrWhiteSpace(answer))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (answers.Count == 0)
            {
                ModelState.AddModelError(
                    "Input.AcceptedAnswers",
                    "Enter at least one accepted answer.");
            }

            break;
        }

        case "Matching":
        {
            if (Input.MatchingLeftItems.Count !=
                Input.MatchingRightItems.Count)
            {
                ModelState.AddModelError(
                    "Input.MatchingLeftItems",
                    "Every matching item must have a corresponding answer.");

                break;
            }

            var leftItems = Input.MatchingLeftItems
                .Select(item => item?.Trim() ?? string.Empty)
                .ToList();

            var rightItems = Input.MatchingRightItems
                .Select(item => item?.Trim() ?? string.Empty)
                .ToList();

            if (leftItems.Count < 2)
            {
                ModelState.AddModelError(
                    "Input.MatchingLeftItems",
                    "Matching requires at least two pairs.");
            }

            for (var i = 0; i < leftItems.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(leftItems[i]) ||
                    string.IsNullOrWhiteSpace(rightItems[i]))
                {
                    ModelState.AddModelError(
                        "Input.MatchingLeftItems",
                        $"Please complete both fields for pair {i + 1}.");

                    break;
                }
            }

            if (leftItems.Where(item => !string.IsNullOrWhiteSpace(item))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != leftItems.Count(item =>
                    !string.IsNullOrWhiteSpace(item)))
            {
                ModelState.AddModelError(
                    "Input.MatchingLeftItems",
                    "Matching prompts must be unique.");
            }

            if (rightItems.Where(item => !string.IsNullOrWhiteSpace(item))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != rightItems.Count(item =>
                    !string.IsNullOrWhiteSpace(item)))
            {
                ModelState.AddModelError(
                    "Input.MatchingRightItems",
                    "Matching answers must be unique.");
            }

            if (MatchingExtras.Problem(MatchingExtras.Clean(Input.MatchingExtraItems), rightItems) is string extraProblem)
            {
                ModelState.AddModelError("Input.MatchingExtraItems", extraProblem);
            }

            break;
        }

        case "ShortAnswer":
            if ((Input.ShortAnswerGuide ?? "").Length > ShortAnswer.GuideMaxLength)
                ModelState.AddModelError("Input.ShortAnswerGuide", $"The marking guide can be up to {ShortAnswer.GuideMaxLength:N0} characters.");
            break;

        case "SentenceOrdering":
        {
            var items = Input.OrderingItems
                .Select(item => item?.Trim() ?? string.Empty)
                .ToList();

            if (items.Count < 2)
            {
                ModelState.AddModelError(
                    "Input.OrderingItems",
                    "Sentence Ordering requires at least two items.");
            }

            if (items.Any(string.IsNullOrWhiteSpace))
            {
                ModelState.AddModelError(
                    "Input.OrderingItems",
                    "Please complete every sentence-ordering item.");
            }

            var validItems = items
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();

            if (validItems.Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != validItems.Count)
            {
                ModelState.AddModelError(
                    "Input.OrderingItems",
                    "Sentence-ordering items must be unique.");
            }

            break;
        }
    }
}

private void ConfigureQuestion(Question question)
{
    question.Options.Clear();
    question.AcceptedAnswers.Clear();

    switch (Input.QuestionType)
    {
        
    case "MultipleChoice":
    case "MultipleSelect":
    {
        // Keep each option's original form index while filtering blank options.
        var options = Input.OptionTexts
            .Select((text, index) => new
            {
                OriginalIndex = index,
                Text = text?.Trim() ?? string.Empty
            })
            .Where(option => !string.IsNullOrWhiteSpace(option.Text))
            .ToList();

        foreach (var option in options)
        {
            question.Options.Add(new QuestionOption
            {
                Text = option.Text,
                DisplayOrder = question.Options.Count + 1
            });
        }

        if (Input.QuestionType == "MultipleChoice")
        {
            var correctOption = options.FirstOrDefault(
                option => option.OriginalIndex == Input.CorrectOptionIndex);

            if (correctOption != null)
            {
                question.AcceptedAnswers.Add(
                    new QuestionAcceptedAnswer
                    {
                        AnswerText = correctOption.Text
                    });
            }
        }
        else
        {
            foreach (var correctIndex in Input.CorrectOptionIndices.Distinct())
            {
                var correctOption = options.FirstOrDefault(
                    option => option.OriginalIndex == correctIndex);

                if (correctOption != null)
                {
                    question.AcceptedAnswers.Add(
                        new QuestionAcceptedAnswer
                        {
                            AnswerText = correctOption.Text
                        });
                }
            }
        }

        break;
    }
    
        case "TrueFalse":
        {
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

            if (Input.CorrectOptionIndex is 0 or 1)
            {
                question.AcceptedAnswers.Add(
                    new QuestionAcceptedAnswer
                    {
                        AnswerText = Input.CorrectOptionIndex == 0
                            ? "True"
                            : "False"
                    });
            }

            break;
        }

        case "FillInTheBlank":
        {
            foreach (var answer in Input.AcceptedAnswers
                         .Select(answer => answer?.Trim() ?? string.Empty)
                         .Where(answer => !string.IsNullOrWhiteSpace(answer))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                question.AcceptedAnswers.Add(
                    new QuestionAcceptedAnswer
                    {
                        AnswerText = answer
                    });
            }

            break;
        }

        case "Matching":
        {
            var pairs = Input.MatchingLeftItems
                .Select((left, index) => new
                {
                    Left = left?.Trim() ?? string.Empty,
                    Right = index < Input.MatchingRightItems.Count
                        ? Input.MatchingRightItems[index]?.Trim() ?? string.Empty
                        : string.Empty
                })
                .Where(pair =>
                    !string.IsNullOrWhiteSpace(pair.Left) &&
                    !string.IsNullOrWhiteSpace(pair.Right))
                .Select(pair => new
                {
                    left = pair.Left,
                    right = pair.Right
                })
                .ToList();

            var extras = MatchingExtras.Clean(Input.MatchingExtraItems);
            question.ConfigurationJson =
                System.Text.Json.JsonSerializer.Serialize(
                    new { pairs, extras });

            break;
        }

        case "ShortAnswer":
            question.ConfigurationJson = ShortAnswer.Configuration(Input.ShortAnswerGuide);
            break;

        case "SentenceOrdering":
        {
            var items = Input.OrderingItems
                .Select(item => item?.Trim() ?? string.Empty)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();

            question.ConfigurationJson =
                System.Text.Json.JsonSerializer.Serialize(
                    new { items });

            break;
        }
    }
}
}