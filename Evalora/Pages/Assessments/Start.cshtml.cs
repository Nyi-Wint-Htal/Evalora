using System.Net.Mail;
using System.Text.Json;
using Evalora.Data;
using Evalora.Configuration;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Npgsql;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Pages.Assessments;

[EnableRateLimiting(RateLimitPolicies.StudentStart)]
public class StartModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly AttemptAccessService _access;
    private readonly StudentClassService _classes;
    private readonly AssessmentOptions _options;
    private readonly ILogger<StartModel> _logger;

    public StartModel(
        EvaloraDbContext context,
        AttemptAccessService access,
        StudentClassService classes,
        IOptions<AssessmentOptions> options,
        ILogger<StartModel> logger)
    {
        _context = context;
        _access = access;
        _classes = classes;
        _options = options.Value;
        _logger = logger;
    }

    public Test? Assessment { get; private set; }

    public TeacherAssessment? TeacherAssessment { get; private set; }

    // True when the teacher has closed this link.
    public bool IsClosed { get; private set; }

    // True when the entered email already has an in-progress attempt
    // that this browser cannot open, so the resume code is required.
    public bool ResumeCodeRequired { get; private set; }

    [BindProperty]
    public StudentDetails Input { get; set; } = new();

    public class StudentDetails
    {
        public string StudentName { get; set; } = string.Empty;
        public string StudentEmail { get; set; } = string.Empty;
        public string? ResumeCode { get; set; }
        public string? ClassCode { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(Guid publicId)
    {
        TeacherAssessment = await LoadTeacherAssessmentAsync(publicId);
        Assessment = TeacherAssessment?.Test;

        if (TeacherAssessment == null || Assessment == null)
        {
            return NotFound();
        }

        IsClosed = !TeacherAssessment.IsOpen;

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

        if (string.IsNullOrWhiteSpace(Input.ClassCode))
        {
            ModelState.AddModelError(
                "Input.ClassCode",
                StudentClassService.Message(StudentClassService.Problem.Missing));
        }

        TeacherAssessment = await LoadTeacherAssessmentAsync(publicId);
        Assessment = TeacherAssessment?.Test;

        if (TeacherAssessment == null || Assessment == null)
        {
            return NotFound();
        }

        if (!TeacherAssessment.IsOpen)
        {
            IsClosed = true;
            return Page();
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
        var existingAttempt = await FindExistingAttemptAsync(normalizedEmail);

        if (existingAttempt != null)
        {
            return await ResumeExistingAttemptAsync(publicId, existingAttempt);
        }

        // The class comes only from the typed code, resolved against this
        // link's teacher; no class or teacher id is accepted from the form.
        var (studentClass, classProblem) = await _classes.ResolveForNewAttemptAsync(
            Input.ClassCode, TeacherAssessment, Assessment);

        if (studentClass == null)
        {
            ModelState.AddModelError("Input.ClassCode", StudentClassService.Message(classProblem));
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
            var attempt = new TestAttempt
            {
                TestId = Assessment.Id,
                TestVersionId = version.Id,
                TeacherAssessmentId = TeacherAssessment.Id,
                StudentClassId = studentClass.Id,
                AttemptPublicId = Guid.NewGuid(),

                StudentName = studentName,
                StudentEmail = studentEmail,
                NormalizedEmail = normalizedEmail,

                StartedAt = DateTime.UtcNow,
                DeadlineAt = Assessment.TimeLimitMinutes.HasValue
                    ? DateTime.UtcNow.AddMinutes(Assessment.TimeLimitMinutes.Value)
                    : null,
                IsCompleted = false
            };

            var credentials = _access.IssueNewCredentials(attempt);

            _context.TestAttempts.Add(attempt);

            // Save first so the database generates the attempt ID. The
            // unique index on (TeacherAssessmentId, NormalizedEmail) makes
            // this fail if a concurrent request already created an attempt.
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

            _access.WriteCookie(Response, attempt, credentials);

            _logger.LogInformation(
                "Attempt {AttemptId} started for teacher assessment {TeacherAssessmentId}.",
                attempt.Id,
                TeacherAssessment.Id);

            return RedirectToPage(
                "./Take",
                new { publicId, attemptPublicId = attempt.AttemptPublicId });
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent request (double click, second tab) created the
            // attempt first. Continue with that attempt instead.
            await transaction.RollbackAsync();
            _context.ChangeTracker.Clear();

            var concurrentAttempt = await FindExistingAttemptAsync(normalizedEmail);

            if (concurrentAttempt != null)
            {
                return await ResumeExistingAttemptAsync(publicId, concurrentAttempt);
            }

            ModelState.AddModelError(
                string.Empty,
                "We couldn't start your assessment. Please try again.");

            return Page();
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();

            _logger.LogError(
                ex,
                "Failed to start an attempt for teacher assessment {TeacherAssessmentId}.",
                TeacherAssessment.Id);

            ModelState.AddModelError(
                string.Empty,
                "We couldn't start your assessment. Please try again.");

            return Page();
        }
    }

    private Task<TestAttempt?> FindExistingAttemptAsync(string normalizedEmail)
    {
        return _context.TestAttempts
            .Include(a => a.Questions)
            .Where(a =>
                a.TeacherAssessmentId == TeacherAssessment!.Id &&
                a.NormalizedEmail == normalizedEmail)
            .OrderByDescending(a => a.StartedAt)
            .FirstOrDefaultAsync();
    }

    private async Task<IActionResult> ResumeExistingAttemptAsync(
        Guid publicId,
        TestAttempt existingAttempt)
    {
        if (existingAttempt.IsCompleted)
        {
            ModelState.AddModelError(
                string.Empty,
                "You have already completed this assessment.");

            return Page();
        }

        if (existingAttempt.Questions.Count == 0)
        {
            // An incomplete attempt without questions may be an old
            // or partially created record. Do not create another one
            // silently; report it so it can be investigated.
            ModelState.AddModelError(
                string.Empty,
                "Your existing attempt has no saved questions. Please contact your teacher.");

            return Page();
        }

        // The class can't change once an attempt has one: the code must be
        // that class's. An attempt from before class codes takes the class
        // of a valid code, but only once this browser has proven access.
        var (studentClass, classProblem) = await _classes.ResolveForResumeAsync(
            Input.ClassCode, existingAttempt, TeacherAssessment!, Assessment!);

        if (studentClass == null)
        {
            ModelState.AddModelError("Input.ClassCode", StudentClassService.Message(classProblem));
            return Page();
        }

        var redirect = RedirectToPage(
            "./Take",
            new { publicId, attemptPublicId = existingAttempt.AttemptPublicId });

        // Same browser: continue directly.
        if (_access.HasAccess(Request, existingAttempt))
        {
            if (existingAttempt.StudentClassId == null)
            {
                existingAttempt.StudentClassId = studentClass.Id;
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        "Your attempt was being updated. Please try again.");

                    return Page();
                }
            }

            return redirect;
        }

        // Another browser or device: the resume code is required.
        ResumeCodeRequired = true;

        if (existingAttempt.FailedResumeAttempts >= _options.MaxFailedResumeAttempts)
        {
            ModelState.AddModelError(
                string.Empty,
                "Too many incorrect resume codes were entered for this attempt. " +
                "Please ask your teacher for a new resume code.");

            return Page();
        }

        if (string.IsNullOrWhiteSpace(Input.ResumeCode))
        {
            ModelState.AddModelError(
                string.Empty,
                "You have already started this assessment. Enter your resume code to continue on this device.");

            return Page();
        }

        if (!_access.ResumeCodeMatches(existingAttempt, Input.ResumeCode))
        {
            // Atomic increment so parallel guesses are all counted.
            await _context.TestAttempts
                .Where(a => a.Id == existingAttempt.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(
                    a => a.FailedResumeAttempts,
                    a => a.FailedResumeAttempts + 1));

            _logger.LogWarning(
                "Incorrect resume code entered for attempt {AttemptId}.",
                existingAttempt.Id);

            ModelState.AddModelError(
                "Input.ResumeCode",
                "That resume code is not correct.");

            return Page();
        }

        // Valid code: move the attempt to this browser. The previous
        // browser loses access.
        var credentials = _access.RotateAccessToken(
            existingAttempt,
            AttemptAccessService.NormalizeResumeCode(Input.ResumeCode));

        existingAttempt.StudentClassId ??= studentClass.Id;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(
                string.Empty,
                "Your attempt was being updated. Please try again.");

            return Page();
        }

        _access.WriteCookie(Response, existingAttempt, credentials);

        _logger.LogInformation(
            "Attempt {AttemptId} resumed on a new device.",
            existingAttempt.Id);

        return redirect;
    }

    // Question count and total marks of the current published version,
    // shown on the start screen. Loaded only when the page is rendered.
    public int QuestionCount { get; private set; }

    public decimal TotalMarks { get; private set; }

    public override async Task OnPageHandlerExecutionAsync(
        Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context,
        Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Result is PageResult && Assessment != null && !IsClosed)
        {
            var summary = await _context.TestFormatRules
                .AsNoTracking()
                .Where(r => r.TestVersion.TestId == Assessment.Id &&
                            r.TestVersion.VersionNumber == _context.TestVersions
                                .Where(v => v.TestId == Assessment.Id)
                                .Max(v => v.VersionNumber))
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Count = g.Sum(r => r.QuestionCount),
                    Marks = g.Sum(r => r.QuestionCount * r.MarksPerQuestion)
                })
                .FirstOrDefaultAsync();
            QuestionCount = summary?.Count ?? 0;
            TotalMarks = summary?.Marks ?? 0;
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

            // Extra answers (no matching item) are mixed in with the real ones.
            var rightItems = pairs
                .Where(pair => pair.TryGetProperty("right", out _))
                .Select(pair => pair.GetProperty("right").GetString() ?? string.Empty)
                .Concat(MatchingExtras.Read(document.RootElement))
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
