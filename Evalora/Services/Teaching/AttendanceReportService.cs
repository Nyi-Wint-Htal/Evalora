using System.Globalization;
using System.Text;
using Evalora.Data;
using Evalora.Models;
using Evalora.Models.Teaching;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services.Teaching;

/// <summary>
/// Attendance figures, always computed from class records (never stored totals).
/// <list type="bullet">
/// <item>Classes: every class record in the period, except originals that were rescheduled (their replacement is counted instead, on its own date).</item>
/// <item>Teaching obligations: classes minus school cancellations.</item>
/// <item>Missed: teacher absent + teacher cancelled.</item>
/// <item>Completion: conducted ÷ (conducted + missed). Pending classes are left out until recorded.</item>
/// </list>
/// </summary>
public class AttendanceReportService
{
    public const string Formulas =
        "Classes = all classes in the period, not counting originals that were rescheduled (the replacement counts instead). " +
        "Obligations = classes − school cancellations. Missed = teacher absent + teacher cancelled. " +
        "Completion = conducted ÷ (conducted + missed); pending classes are not included until they are recorded.";

    private readonly EvaloraDbContext _db;
    private readonly ClassSessionService _sessions;

    public AttendanceReportService(EvaloraDbContext db, ClassSessionService sessions)
    {
        _db = db;
        _sessions = sessions;
    }

    public record Totals(int Classes, int Conducted, int TeacherAbsent, int TeacherCancelled, int SchoolCancelled, int Pending, int Rescheduled)
    {
        public int Obligations => Classes - SchoolCancelled;
        public int Missed => TeacherAbsent + TeacherCancelled;
        public int Decided => Conducted + Missed;
        public double? Completion => Decided == 0 ? null : (double)Conducted / Decided;
        public string CompletionText => Completion is double c ? c.ToString("P0", CultureInfo.InvariantCulture).Replace(" ", "") : "—";

        public static Totals From(IEnumerable<ClassSession> sessions)
        {
            int classes = 0, conducted = 0, absent = 0, tCancel = 0, sCancel = 0, pending = 0, moved = 0;
            foreach (var s in sessions)
            {
                switch (s.Status)
                {
                    case ClassStatus.Rescheduled: moved++; continue;
                    case ClassStatus.Conducted: conducted++; break;
                    case ClassStatus.TeacherAbsent: absent++; break;
                    case ClassStatus.TeacherCancelled: tCancel++; break;
                    case ClassStatus.SchoolCancelled: sCancel++; break;
                    default: pending++; break;
                }
                classes++;
            }
            return new Totals(classes, conducted, absent, tCancel, sCancel, pending, moved);
        }
    }

    public record TeacherDay(ApplicationUser Teacher, List<ClassSession> Sessions)
    {
        public Totals Totals => Totals.From(Sessions);
        public bool HasClasses => Sessions.Count > 0;
    }

    public record DailyOverview(DateOnly Date, List<TeacherDay> Teachers, Totals Totals, SchoolClosure? Closure);

    public record TeacherRow(string TeacherId, string Name, string? Username, bool IsActive, Totals Totals);

    public record PeriodReport(DateOnly From, DateOnly To, List<TeacherRow> Rows, Totals Totals);

    /// <summary>Every active teacher, plus inactive ones who still have classes that day.</summary>
    public async Task<DailyOverview> DailyAsync(DateOnly date, string? teacherId = null)
    {
        await _sessions.EnsureOccurrencesAsync(date, date);
        var sessions = await _db.ClassSessions.AsNoTracking()
            .Include(s => s.RescheduledFrom).Include(s => s.RescheduledTo)
            .Where(s => s.Date == date && (teacherId == null || s.TeacherId == teacherId))
            .OrderBy(s => s.StartTime).ThenBy(s => s.Id)
            .ToListAsync();
        var byTeacher = sessions.GroupBy(s => s.TeacherId).ToDictionary(g => g.Key, g => g.ToList());

        var teachers = await _sessions.TeachersAsync(includeInactive: true);
        var days = teachers
            .Where(t => (teacherId == null || t.Id == teacherId) && (t.IsActive || byTeacher.ContainsKey(t.Id)))
            .Select(t => new TeacherDay(t, byTeacher.GetValueOrDefault(t.Id) ?? new List<ClassSession>()))
            .OrderByDescending(d => d.HasClasses).ThenBy(d => d.Sessions.FirstOrDefault()?.StartTime).ThenBy(d => d.Teacher.FullName)
            .ToList();
        var closure = await _db.SchoolClosures.AsNoTracking().FirstOrDefaultAsync(c => c.Date == date);
        return new DailyOverview(date, days, Totals.From(sessions), closure);
    }

    public async Task<PeriodReport> PeriodAsync(DateOnly from, DateOnly to, string? teacherId = null)
    {
        await _sessions.EnsureOccurrencesAsync(from, to);
        var sessions = await _db.ClassSessions.AsNoTracking()
            .Where(s => s.Date >= from && s.Date <= to && (teacherId == null || s.TeacherId == teacherId))
            .Select(s => new ClassSession { TeacherId = s.TeacherId, Status = s.Status })
            .ToListAsync();
        var byTeacher = sessions.GroupBy(s => s.TeacherId).ToDictionary(g => g.Key, g => g.ToList());
        var teachers = await _sessions.TeachersAsync(includeInactive: true);
        var rows = teachers
            .Where(t => (teacherId == null || t.Id == teacherId) && (t.IsActive || byTeacher.ContainsKey(t.Id)))
            .Select(t => new TeacherRow(t.Id, t.FullName, t.UserName, t.IsActive,
                Totals.From(byTeacher.GetValueOrDefault(t.Id) ?? new List<ClassSession>())))
            .OrderBy(r => r.Name)
            .ToList();
        return new PeriodReport(from, to, rows, Totals.From(sessions));
    }

    /// <summary>Every class in the period, for the detailed export.</summary>
    public async Task<List<ClassSession>> ClassesAsync(DateOnly from, DateOnly to, string? teacherId = null)
    {
        await _sessions.EnsureOccurrencesAsync(from, to);
        return await _db.ClassSessions.AsNoTracking()
            .Include(s => s.RescheduledFrom).Include(s => s.RescheduledTo)
            .Where(s => s.Date >= from && s.Date <= to && (teacherId == null || s.TeacherId == teacherId))
            .OrderBy(s => s.Date).ThenBy(s => s.StartTime).ThenBy(s => s.Id)
            .ToListAsync();
    }

    // ------------------------------------------------------------------
    // CSV (opens in Excel: UTF-8 with BOM, formula injection neutralised)
    // ------------------------------------------------------------------

    public static byte[] ToCsv(IEnumerable<IEnumerable<object?>> rows)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            sb.AppendJoin(',', row.Select(Cell));
            sb.Append("\r\n");
        }
        var bom = Encoding.UTF8.GetPreamble();
        return bom.Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            double d => d.ToString("0.####", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        // Text that a spreadsheet would treat as a formula is prefixed with an apostrophe.
        if (value is string && text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    public static IEnumerable<object?> SummaryHeader() => new object?[]
    {
        "Teacher", "Username", "Classes", "Obligations", "Conducted", "Missed", "Teacher absent",
        "Teacher cancelled", "School cancelled", "Rescheduled (moved)", "Pending", "Completion %"
    };

    public static IEnumerable<object?> SummaryRow(string name, string? username, Totals t) => new object?[]
    {
        name, username, t.Classes, t.Obligations, t.Conducted, t.Missed, t.TeacherAbsent,
        t.TeacherCancelled, t.SchoolCancelled, t.Rescheduled, t.Pending,
        t.Completion is double c ? Math.Round(c * 100, 1) : null
    };
}
