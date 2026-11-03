using System.Security.Claims;
using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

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

    public int TeacherAssessmentId { get; private set; }

    public Guid PublicId { get; private set; }

    public List<StudentResult> AllStudentResults { get; private set; } = new();

    public List<StudentResult> StudentResults { get; private set; } = new();

    public int TotalSubmissions { get; private set; }

    public int ConsentedSubmissions { get; private set; }

    public decimal AveragePercentage { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var teacherId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(teacherId))
        {
            return Forbid();
        }

        // The route ID is now TeacherAssessment.Id, not Test.Id.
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
        {
            return NotFound();
        }

        TeacherAssessmentId = selection.Id;
        PublicId = selection.PublicId;
        Assessment = selection.Test;

        // Only completed attempts linked to this teacher's selection.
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

        TotalSubmissions = attempts.Count;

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

        // Only students who consented appear in the shareable table.
        StudentResults = AllStudentResults
            .Where(a => a.ScoreSharingConsent)
            .ToList();

        ConsentedSubmissions = StudentResults.Count;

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