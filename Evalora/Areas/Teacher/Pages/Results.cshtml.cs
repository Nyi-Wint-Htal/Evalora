
using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Teacher.Pages;

[Authorize(Roles = "Teacher")]
public class ResultsModel : PageModel
{
    private readonly EvaloraDbContext _context;
    private readonly ILogger<ResultsModel> _logger;

    public ResultsModel(
        EvaloraDbContext context,
        ILogger<ResultsModel> logger)
    {
        _context = context;
        _logger = logger;
    }

    public List<InProgressAttempt> InProgressAttempts { get; private set; } = new();

    public Test? Assessment { get; private set; }

    public int TeacherAssessmentId { get; private set; }

    public Guid PublicId { get; private set; }

    public List<StudentResult> AllStudentResults { get; private set; } = new();

    public List<StudentResult> StudentResults { get; private set; } = new();

    public int TotalSubmissions { get; private set; }

    public int ConsentedSubmissions { get; private set; }

    public decimal? AveragePercentage { get; private set; }

    public decimal? HighestPercentage { get; private set; }

    public decimal? LowestPercentage { get; private set; }

    public decimal? MedianPercentage { get; private set; }

    public decimal? AverageScore { get; private set; }

    public decimal? AverageMaxScore { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
            return Forbid();

        var selection = await _context.TeacherAssessments
            .AsNoTracking()
            .Include(ta => ta.Test)
                .ThenInclude(t => t.Subject)
            .Include(ta => ta.Test)
                .ThenInclude(t => t.Level)
            .FirstOrDefaultAsync(ta =>
                ta.Id == id &&
                ta.TeacherId == teacherId);

        if (selection == null)
            return NotFound();

        TeacherAssessmentId = selection.Id;
        PublicId = selection.PublicId;
        Assessment = selection.Test;

        var attempts = await _context.TestAttempts
            .AsNoTracking()
            .Where(a =>
                a.TeacherAssessmentId == selection.Id &&
                a.IsCompleted &&
                a.SubmittedAt != null)
            .OrderBy(a => a.SubmittedAt)
            .Select(a => new
            {
                a.StudentName,
                a.StudentEmail,
                Score = a.Score ?? 0m,
                MaxScore = a.MaxScore ?? 0m,
                SubmittedAt = a.SubmittedAt!.Value,
                a.ScoreSharingConsent,
                AttemptId = a.Id
            })
            .ToListAsync();

        AllStudentResults = attempts
            .Select(a => new StudentResult
            {
                AttemptId = a.AttemptId,
                StudentName = a.StudentName,
                StudentEmail = a.StudentEmail,
                Score = a.Score,
                MaxScore = a.MaxScore,
                SubmittedAt = a.SubmittedAt,
                ScoreSharingConsent = a.ScoreSharingConsent,
                Percentage = a.MaxScore > 0
                    ? Math.Round(a.Score / a.MaxScore * 100m, 2)
                    : 0m
            })
            .ToList();

        // All private statistics use every completed submission.
        TotalSubmissions = AllStudentResults.Count;

        var percentages = AllStudentResults
            .Select(r => r.Percentage)
            .OrderBy(p => p)
            .ToList();

        if (TotalSubmissions > 0)
        {
            AveragePercentage = Math.Round(
                percentages.Average(), 2);

            HighestPercentage = percentages.Max();
            LowestPercentage = percentages.Min();

            int middle = percentages.Count / 2;

            MedianPercentage = percentages.Count % 2 == 0
                ? Math.Round(
                    (percentages[middle - 1] + percentages[middle]) / 2m,
                    2)
                : percentages[middle];

            AverageScore = Math.Round(
                AllStudentResults.Average(r => r.Score), 2);

            AverageMaxScore = Math.Round(
                AllStudentResults.Average(r => r.MaxScore), 2);
        }

        // Public/shareable results remain consent-only.
        StudentResults = AllStudentResults
            .Where(r => r.ScoreSharingConsent)
            .ToList();

        ConsentedSubmissions = StudentResults.Count;

        InProgressAttempts = await _context.TestAttempts
            .AsNoTracking()
            .Where(a =>
                a.TeacherAssessmentId == selection.Id &&
                !a.IsCompleted)
            .OrderBy(a => a.StartedAt)
            .Select(a => new InProgressAttempt
            {
                AttemptId = a.Id,
                StudentName = a.StudentName,
                StudentEmail = a.StudentEmail,
                StartedAt = a.StartedAt,
                DeadlineAt = a.DeadlineAt
            })
            .ToListAsync();

        return Page();
    }

    // Issues a new resume code for an in-progress attempt that belongs
    // to this teacher. The code is shown to the teacher once; only its
    // hash is stored. The student's current browser keeps working.
    public async Task<IActionResult> OnPostIssueResumeCodeAsync(int id, int attemptId)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
            return Forbid();

        var attempt = await _context.TestAttempts
            .FirstOrDefaultAsync(a =>
                a.Id == attemptId &&
                a.TeacherAssessmentId == id &&
                a.TeacherAssessment != null &&
                a.TeacherAssessment.TeacherId == teacherId);

        if (attempt == null)
            return NotFound();

        if (attempt.IsCompleted)
        {
            return RedirectToPage(new { id });
        }

        var code = AttemptAccessService.GenerateResumeCode();
        attempt.ResumeCodeHash = AttemptAccessService.Hash(code);
        attempt.FailedResumeAttempts = 0;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // The student saved or submitted at the same moment; ask the
            // teacher to retry rather than overwrite newer data.
            return RedirectToPage(new { id });
        }

        _logger.LogInformation(
            "Teacher issued a new resume code for attempt {AttemptId}.",
            attempt.Id);

        TempData["IssuedResumeCode"] = AttemptAccessService.FormatResumeCode(code);
        TempData["IssuedResumeCodeStudent"] = attempt.StudentName;

        return RedirectToPage(new { id });
    }

    public class InProgressAttempt
    {
        public int AttemptId { get; set; }

        public string StudentName { get; set; } = string.Empty;

        public string StudentEmail { get; set; } = string.Empty;

        public DateTime StartedAt { get; set; }

        public DateTime? DeadlineAt { get; set; }
    }

    public class StudentResult
    {
        public int AttemptId { get; set; }

        public string StudentName { get; set; } = string.Empty;

        public string StudentEmail { get; set; } = string.Empty;

        public decimal Score { get; set; }

        public decimal MaxScore { get; set; }

        public decimal Percentage { get; set; }

        public DateTime SubmittedAt { get; set; }

        public bool ScoreSharingConsent { get; set; }
    }
}
