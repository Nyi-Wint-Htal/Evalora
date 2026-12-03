using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Tests;

[Authorize(Roles = "Admin")]
public class ResultsModel : PageModel
{
    private readonly EvaloraDbContext _context;

    public ResultsModel(EvaloraDbContext context)
    {
        _context = context;
    }

    public Test? Assessment { get; private set; }

    // All submitted attempts: private staff review.
    public List<StudentResult> AllStudentResults { get; private set; } = new();

// Only students who consented: shareable results.
    public List<StudentResult> StudentResults { get; private set; } = new();

    public int TotalSubmissions { get; private set; }

    public int ConsentedSubmissions { get; private set; }

    public decimal? AveragePercentage { get; private set; }

    // Statistics over every submission (Admin-only page), null when there are none.
    public decimal? OverallAverage { get; private set; }
    public decimal? Highest { get; private set; }
    public decimal? Lowest { get; private set; }
    public decimal? Median { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        // Load the assessment.
        Assessment = await _context.Tests
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id);

        if (Assessment == null)
        {
            return NotFound();
        }

        // Results are now stored directly in TestAttempts.
        var attempts = await _context.TestAttempts
            .AsNoTracking()
            .Where(a =>
                a.TestId == id &&
                a.IsCompleted &&
                a.SubmittedAt != null)
            .OrderBy(a => a.SubmittedAt)
            .Select(a => new
            {
                AttemptId = a.Id,
                a.StudentName,
                a.StudentEmail,
                Score = a.Score ?? 0m,
                MaxScore = a.MaxScore ?? 0m,
                SubmittedAt = a.SubmittedAt!.Value,
                a.ScoreSharingConsent
            })
            .ToListAsync();
// Count all completed submissions, regardless of consent.
        TotalSubmissions = attempts.Count;

// Create the private review list.
        AllStudentResults = attempts
            .Select(a => new StudentResult
            {
                AttemptId = a.AttemptId,
                StudentName = a.StudentName,
                StudentEmail = a.StudentEmail,
                Score = a.Score,
                MaxScore = a.MaxScore,
                Percentage = a.MaxScore > 0
                    ? Math.Round(a.Score / a.MaxScore * 100m, 2)
                    : 0m,
                SubmittedAt = a.SubmittedAt,
                ScoreSharingConsent = a.ScoreSharingConsent
            })
            .ToList();

// Create a separate list for public sharing.
        StudentResults = AllStudentResults
            .Where(a => a.ScoreSharingConsent)
            .ToList();

        ConsentedSubmissions = StudentResults.Count;

        AveragePercentage = StudentResults.Count > 0
            ? Math.Round(StudentResults.Average(a => a.Percentage), 2)
            : null;

        if (AllStudentResults.Count > 0)
        {
            var sorted = AllStudentResults.Select(r => r.Percentage).Order().ToList();
            OverallAverage = Math.Round(sorted.Average(), 2);
            Highest = sorted[^1];
            Lowest = sorted[0];
            Median = sorted.Count % 2 == 1
                ? sorted[sorted.Count / 2]
                : Math.Round((sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2m, 2);
        }
        return Page();
    }

    public class StudentResult
    
    {
        
        public int AttemptId { get; set; }

        public bool ScoreSharingConsent { get; set; }
        public string StudentName { get; set; } = string.Empty;

        public string StudentEmail { get; set; } = string.Empty;

        public decimal Score { get; set; }

        public decimal MaxScore { get; set; }

        public decimal Percentage { get; set; }

        public DateTime SubmittedAt { get; set; }
    }
}