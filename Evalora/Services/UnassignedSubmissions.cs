using Evalora.Data;
using Evalora.Services.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services;

/// <summary>
/// Attempts without a class: those made before class codes existed
/// ("Unassigned" in results). A Super Admin can delete all of them at once,
/// for example when they were test data. Permanent: answers, the attempts'
/// question snapshots and the attempts themselves are removed.
/// </summary>
public class UnassignedSubmissions
{
    private readonly EvaloraDbContext _db;
    private readonly ActivityLog _log;

    public UnassignedSubmissions(EvaloraDbContext db, ActivityLog log)
    {
        _db = db;
        _log = log;
    }

    public sealed record Counts(int Submitted, int Unfinished)
    {
        public int Total => Submitted + Unfinished;
    }

    public async Task<Counts> CountAsync()
    {
        var rows = await _db.TestAttempts.AsNoTracking()
            .Where(a => a.StudentClassId == null)
            .GroupBy(a => a.IsCompleted && a.SubmittedAt != null)
            .Select(g => new { Submitted = g.Key, Count = g.Count() })
            .ToListAsync();
        return new Counts(rows.Where(r => r.Submitted).Sum(r => r.Count), rows.Where(r => !r.Submitted).Sum(r => r.Count));
    }

    public enum Outcome { Deleted, CountChanged, NothingToDelete }

    /// <summary>
    /// Deletes every attempt without a class, in one transaction. Refuses if the
    /// number differs from <paramref name="expectedTotal"/> (what the admin
    /// confirmed), so nothing the admin didn't see is deleted.
    /// </summary>
    public async Task<(Outcome Outcome, Counts Counts)> DeleteAllAsync(string actorId, int expectedTotal)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var counts = await CountAsync();
        if (counts.Total == 0) return (Outcome.NothingToDelete, counts);
        if (counts.Total != expectedTotal) return (Outcome.CountChanged, counts);

        var ids = _db.TestAttempts.Where(a => a.StudentClassId == null).Select(a => a.Id);
        await _db.SubmissionAnswers.Where(x => ids.Contains(x.TestAttemptId)).ExecuteDeleteAsync();
        await _db.AttemptQuestions.Where(x => ids.Contains(x.TestAttemptId)).ExecuteDeleteAsync();
        var deleted = await _db.TestAttempts.Where(a => a.StudentClassId == null).ExecuteDeleteAsync();
        if (deleted != counts.Total)
        {
            // An attempt changed meanwhile: undo everything.
            await tx.RollbackAsync();
            return (Outcome.CountChanged, await CountAsync());
        }

        // Counts only: no student names, emails or answers in the log.
        _log.Add(actorId, "attempts.unassigned-deleted", "TestAttempt", null,
            $"Permanently deleted {counts.Submitted} submitted and {counts.Unfinished} unfinished attempt(s) made without a class code.");
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return (Outcome.Deleted, counts);
    }
}
