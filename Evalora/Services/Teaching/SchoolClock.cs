using Evalora.Data;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services.Teaching;

/// <summary>
/// "Today" and "now" in the school's time zone (System settings), never the
/// server's. Attendance dates and class times are school-local.
/// </summary>
public class SchoolClock
{
    private readonly EvaloraDbContext _db;
    private readonly TimeProvider _time;
    private TimeZoneInfo? _zone;

    public SchoolClock(EvaloraDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    public TimeZoneInfo Zone => _zone ??= Resolve(
        _db.SystemSettings.AsNoTracking().Select(s => s.SchoolTimeZone).FirstOrDefault());

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(_time.GetUtcNow().UtcDateTime, Zone);

    public DateOnly Today => DateOnly.FromDateTime(Now);

    public string TimeZoneLabel
    {
        get
        {
            var offset = Zone.GetUtcOffset(_time.GetUtcNow().UtcDateTime);
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            return $"{Zone.Id} (UTC{sign}{offset:hh\\:mm})";
        }
    }

    /// <summary>A UTC timestamp in school-local time.</summary>
    public DateTime Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    /// <summary>Short abbreviation-free label for times shown in the UI, e.g. "UTC+07:00".</summary>
    public string OffsetLabel
    {
        get
        {
            var offset = Zone.GetUtcOffset(_time.GetUtcNow().UtcDateTime);
            return offset == TimeSpan.Zero ? "UTC" : $"UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}";
        }
    }

    /// <summary>Converts a school-local date and time to UTC.</summary>
    public DateTime ToUtc(DateOnly date, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time, DateTimeKind.Unspecified), Zone);

    public static bool IsValidZone(string? id) => id != null && TryFind(id) != null;

    public static TimeZoneInfo Resolve(string? id) =>
        (id is null ? null : TryFind(id)) ?? TryFind(Models.SystemSettings.DefaultTimeZone) ?? TimeZoneInfo.Utc;

    private static TimeZoneInfo? TryFind(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { return null; }
        catch (InvalidTimeZoneException) { return null; }
    }
}
