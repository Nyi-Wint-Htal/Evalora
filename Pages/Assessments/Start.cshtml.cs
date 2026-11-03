using System.Net.Mail;
using System.Text.Json;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Pages.Assessments;

public class StartModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public StartModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public Test? Assessment { get; private set; }

    public TeacherAssessment? TeacherAssessment { get; private set; }

    [BindProperty]
    public StudentDetails Input { get; set; } = new();

    public class StudentDetails
    {
        public string StudentName { get; set; } = string.Empty;
        public string StudentEmail { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync(Guid publicId)
    {
        TeacherAssessment = await LoadTeacherAssessmentAsync(publicId);
        Assessment = TeacherAssessment?.Test;

        if (TeacherAssessment == null || Assessment == null)
        {
            return NotFound();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid publicId)
    {
        var studentName = Input.StudentName?.Trim() ?? string.Empty;
        var studentEmail = Input.StudentEmail?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(studentName))
        {
            ModelState.AddModelError(
                "Input.StudentName",
                "Please enter your name.");
        }
        else if (studentName.Length > 200)
        {
            ModelState.AddModelError(
                "Input.StudentName",
                "Your name must be 200 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(studentEmail))
        {
            ModelState.AddModelError(
                "Input.StudentEmail",
                "Please enter your email address.");
        }
        else if (studentEmail.Length > 256 ||
                 !MailAddress.TryCreate(studentEmail, out _))
        {
            ModelState.AddModelError(
                "Input.StudentEmail",
                "Please enter a valid email address.");
        }

        TeacherAssessment = await LoadTeacherAssessmentAsync(publicId);
        Assessment = TeacherAssessment?.Test;

        if (TeacherAssessment == null || Assessment == null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
            return Page();

        var normalizedEmail = studentEmail.ToUpperInvariant();

        // Get the current published version.
        var version = await _context.TestVersions
            .Where(v => v.TestId == Assessment.Id)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();

        if (version == null)
        {
            ModelState.AddModelError(
                string.Empty,
                "This assessment has no published version.");

            return Page();
        }

        // If this student already has an attempt, resume it rather
        // than generating another random question selection.
        var existingAttempt = await _context.TestAttempts
            .Include(a => a.Questions)
            .Where(a =>
                a.TeacherAssessmentId == TeacherAssessment.Id &&
                a.NormalizedEmail == normalizedEmail)
            .OrderByDescending(a => a.StartedAt)
            .FirstOrDefaultAsync();
        
        if (existingAttempt != null)
        {
            if (existingAttempt.IsCompleted)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "You have already completed this assessment.");

                return Page();
            }

            if (existingAttempt.Questions.Count > 0)
            {
                return RedirectToPage(
                    "./Take",
                    new { publicId, attemptId = existingAttempt.Id });
            }

            // An incomplete attempt without questions may be an old
            // or partially created record. Do not create another one
            // silently; report it so it can be investigated.
            ModelState.AddModelError(
                string.Empty,
                "Your existing attempt has no saved questions. Please contact your teacher.");

            return Page();
        }

        var rules = await _context.TestFormatRules
            .Where(r =>
                r.TestId == Assessment.Id &&
                r.TestVersionId == version.Id)
            .OrderBy(r => r.QuestionType)
            .ToListAsync();

        if (rules.Count == 0 ||
            rules.Any(r => r.QuestionCount <= 0 ||
                           r.MarksPerQuestion <= 0))
        {
            ModelState.AddModelError(
                string.Empty,
                "The assessment format is not configured correctly.");

            return Page();
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        try
        {
            // Recheck inside the transaction to reduce the chance of
            // creating duplicate attempts from repeated submissions.
            var attemptAlreadyExists = await _context.TestAttempts
                .AnyAsync(a =>
                    a.TeacherAssessmentId == TeacherAssessment.Id &&
                    a.NormalizedEmail == normalizedEmail);
            
            if (attemptAlreadyExists)
            {
                await transaction.RollbackAsync();

                ModelState.AddModelError(
                    string.Empty,
                    "An attempt for this email already exists. Please reload the page.");

                return Page();
            }

            var attempt = new TestAttempt
            {
                TestId = Assessment.Id,
                TestVersionId = version.Id,
                TeacherAssessmentId = TeacherAssessment.Id,

                StudentName = studentName,
                StudentEmail = studentEmail,
                NormalizedEmail = normalizedEmail,

                StartedAt = DateTime.UtcNow,
                IsCompleted = false
            };
            _context.TestAttempts.Add(attempt);

            // Save first so the database generates the attempt ID.
            await _context.SaveChangesAsync();

            var attemptQuestions = new List<AttemptQuestion>();
            var sortOrder = 1;

            foreach (var rule in rules)
            {
                var candidates = await _context.Questions
                    .AsNoTracking()
                    .Include(q => q.Options)
                    .Include(q => q.AcceptedAnswers)
                    .Where(q =>
                        q.IsActive &&
                        q.SubjectId == Assessment.SubjectId &&
                        q.LevelId == Assessment.LevelId &&
                        q.QuestionType == rule.QuestionType)
                    .ToListAsync();

                if (candidates.Count < rule.QuestionCount)
                {
                    await transaction.RollbackAsync();

                    ModelState.AddModelError(
                        string.Empty,
                        $"There are no longer enough active questions of type {rule.QuestionType}. Please contact your teacher.");

                    return Page();
                }

                var selectedQuestions = candidates
                    .OrderBy(_ => Guid.NewGuid())
                    .Take(rule.QuestionCount)
                    .ToList();

                foreach (var question in selectedQuestions)
                {
                    // Snapshot the question data for this attempt.
                    // This JSON stays server-side; the Take page must
                    // project only student-safe fields when rendering.
                    var questionData = BuildStudentQuestionData(question);

                    // Keep accepted answers and configuration on the
                    // server for future grading.
                    var answerKey = new
                    {
                        acceptedAnswers = question.AcceptedAnswers
                            .Select(a => a.AnswerText)
                            .ToList(),

                        configurationJson = question.ConfigurationJson
                    };

                    attemptQuestions.Add(new AttemptQuestion
                    {
                        TestAttemptId = attempt.Id,
                        SourceQuestionId = question.Id,
                        QuestionText = question.Text,
                        QuestionType = question.QuestionType,
                        QuestionDataJson =
                            JsonSerializer.Serialize(questionData),
                        AnswerKeyJson =
                            JsonSerializer.Serialize(answerKey),
                        SortOrder = sortOrder++,
                        Marks = rule.MarksPerQuestion
                    });
                }
            }

            await _context.AttemptQuestions.AddRangeAsync(attemptQuestions);
            await _context.SaveChangesAsync();

            await transaction.CommitAsync();

            return RedirectToPage(
                "./Take",
                new { publicId, attemptId = attempt.Id });
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();

            ModelState.AddModelError(
                string.Empty,
                "We couldn't start your assessment. Please try again.");

            return Page();
        }
    }

    private async Task<TeacherAssessment?> LoadTeacherAssessmentAsync(
        Guid publicId)
    {
        return await _context.TeacherAssessments
            .AsNoTracking()
            .Include(ta => ta.Test)
            .ThenInclude(t => t.Subject)
            .Include(ta => ta.Test)
            .ThenInclude(t => t.Level)
            .FirstOrDefaultAsync(ta =>
                ta.PublicId == publicId &&
                ta.Test.IsPublished);
    }

    private static object BuildStudentQuestionData(Question question)
    {
        var options = question.Options
            .OrderBy(o => o.DisplayOrder)
            .Select(o => new
            {
                o.Text,
                o.DisplayOrder
            })
            .ToList();

        if (question.QuestionType == "Matching")
        {
            using var document = JsonDocument.Parse(question.ConfigurationJson ?? "{}");
            var pairs = document.RootElement.TryGetProperty("pairs", out var pairElement)
                ? pairElement.EnumerateArray().ToList()
                : new List<JsonElement>();

            var leftItems = pairs
                .Where(pair => pair.TryGetProperty("left", out _))
                .Select(pair => pair.GetProperty("left").GetString() ?? string.Empty)
                .ToList();

            var rightItems = pairs
                .Where(pair => pair.TryGetProperty("right", out _))
                .Select(pair => pair.GetProperty("right").GetString() ?? string.Empty)
                .OrderBy(_ => Guid.NewGuid())
                .ToList();

            return new { leftItems, rightItems };
        }

        if (question.QuestionType == "SentenceOrdering")
        {
            using var document = JsonDocument.Parse(question.ConfigurationJson ?? "{}");
            var items = document.RootElement.TryGetProperty("items", out var itemElement)
                ? itemElement.EnumerateArray()
                    .Select(item => item.GetString() ?? string.Empty)
                    .OrderBy(_ => Guid.NewGuid())
                    .ToList()
                : new List<string>();

            return new { items };
        }

        return new { options };
    }
}
