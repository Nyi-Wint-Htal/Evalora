using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Evalora.Areas.Teacher.Pages;

[Authorize(Roles = "Teacher")]
public class ResultsModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public ResultsModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public Test? Assessment { get; private set; }

    // All results are visible only to the teacher who owns the assessment.
    public List<StudentResult> AllStudentResults { get; private set; } = new();

    // Only consented results are included in the shareable table.
    public List<StudentResult> StudentResults { get; private set; } = new();

    public int TotalSubmissions { get; private set; }

    public int ConsentedSubmissions { get; private set; }

    // Average percentage across all submissions.
    public decimal AveragePercentage { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(teacherId))
        {
            return Forbid();
        }

        // Teachers can access only assessments they created.
        Assessment = await _context.Tests
            .AsNoTracking()
            .Include(t => t.Subject)
            .Include(t => t.Level)
            .FirstOrDefaultAsync(t =>
                t.Id == id &&
                t.CreatedByUserId == teacherId);

        if (Assessment == null)
        {
            return NotFound();
        }

        // Retrieve completed attempts after confirming assessment ownership.
        var attempts = await _context.TestAttempts
            .AsNoTracking()
            .Where(a =>
                a.TestId == Assessment.Id &&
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
                AttemptId = a.Id,
            })
            .ToListAsync();

        TotalSubmissions = attempts.Count;

// Include all completed attempts in the private results list.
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
        
// Only consented results appear in the shareable table.
        StudentResults = AllStudentResults
            .Where(a => a.ScoreSharingConsent)
            .ToList();

        ConsentedSubmissions = StudentResults.Count;

// Calculate the average across all completed attempts.
        AveragePercentage = AllStudentResults.Count > 0
            ? Math.Round(
                AllStudentResults.Average(a => a.Percentage),
                2)
            : 0m;

        return Page();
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