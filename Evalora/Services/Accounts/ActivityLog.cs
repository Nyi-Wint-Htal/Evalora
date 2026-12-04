using Evalora.Data;
using Evalora.Models;

namespace Evalora.Services.Accounts;

/// <summary>Records administrative actions. Entries are added to the caller's unit of work.</summary>
public class ActivityLog
{
    private readonly EvaloraDbContext _db;
    private readonly TimeProvider _time;

    public ActivityLog(EvaloraDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    public void Add(string actorId, string action, string targetType, string? targetId, string summary)
    {
        _db.AdminActivities.Add(new AdminActivity
        {
            ActorId = actorId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Summary = summary.Length > 500 ? summary[..500] : summary,
            CreatedAt = _time.GetUtcNow().UtcDateTime
        });
    }

    public async Task RecordAsync(string actorId, string action, string targetType, string? targetId, string summary)
    {
        Add(actorId, action, targetType, targetId, summary);
        await _db.SaveChangesAsync();
    }
}
