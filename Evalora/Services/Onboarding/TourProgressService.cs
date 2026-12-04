using Evalora.Data;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services.Onboarding;

/// <summary>Reads and records how each user left each tour version.</summary>
public class TourProgressService
{
    private readonly EvaloraDbContext _db;
    public TourProgressService(EvaloraDbContext db) => _db = db;

    /// <summary>Progress rows for the current version of each tour, by tour key.</summary>
    public async Task<Dictionary<string, UserTourProgress>> GetAsync(string userId, IEnumerable<Tour> tours)
    {
        var wanted = tours.ToDictionary(t => t.Key, t => t.Version);
        var keys = wanted.Keys.ToList();
        var rows = await _db.UserTourProgress.AsNoTracking()
            .Where(p => p.UserId == userId && keys.Contains(p.TourKey))
            .ToListAsync();
        return rows.Where(r => wanted[r.TourKey] == r.Version).ToDictionary(r => r.TourKey);
    }

    /// <summary>
    /// Records a finished or skipped tour. A single upsert, so concurrent
    /// requests can't create duplicates; a completed tour stays completed if
    /// a later replay is skipped.
    /// </summary>
    public async Task RecordAsync(string userId, Tour tour, bool completed)
    {
        var outcome = completed ? TourOutcomes.Completed : TourOutcomes.Skipped;
        var now = DateTime.UtcNow;
        DateTime? completedAt = completed ? now : null;
        var times = completed ? 1 : 0;
        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO evalora."UserTourProgress"
                ("UserId", "TourKey", "Version", "Outcome", "CompletedAt", "UpdatedAt", "TimesCompleted")
            VALUES ({userId}, {tour.Key}, {tour.Version}, {outcome}, {completedAt}, {now}, {times})
            ON CONFLICT ("UserId", "TourKey", "Version") DO UPDATE SET
                "Outcome" = CASE WHEN "UserTourProgress"."Outcome" = 'Completed' THEN 'Completed' ELSE EXCLUDED."Outcome" END,
                "CompletedAt" = COALESCE("UserTourProgress"."CompletedAt", EXCLUDED."CompletedAt"),
                "TimesCompleted" = "UserTourProgress"."TimesCompleted" + EXCLUDED."TimesCompleted",
                "UpdatedAt" = EXCLUDED."UpdatedAt"
            """);
    }
}
