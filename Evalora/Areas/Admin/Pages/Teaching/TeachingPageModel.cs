using System.Globalization;
using System.Security.Claims;
using Evalora.Models;
using Evalora.Models.Teaching;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Areas.Admin.Pages.Teaching;

/// <summary>Shared helpers for the Teaching management pages. Administrators only (v1).</summary>
[Authorize(Roles = Roles.Admin)]
public abstract class TeachingPageModel : PageModel
{
    protected TeachingPageModel(ClassSessionService sessions, SchoolClock clock)
    {
        Sessions = sessions;
        Clock = clock;
    }

    protected ClassSessionService Sessions { get; }
    public SchoolClock Clock { get; }

    public List<ApplicationUser> Teachers { get; protected set; } = new();

    protected string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    protected void Flash(ServiceResult result, string success)
    {
        if (result.Ok) TempData["SuccessMessage"] = success;
        else TempData["ErrorMessage"] = result.Error;
    }

    public static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Hm(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Range(TimeOnly s, TimeOnly e) => $"{Hm(s)}–{Hm(e)}";

    /// <summary>Monday-first week, as schools usually read a timetable.</summary>
    public static readonly DayOfWeek[] Week =
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    };

    public static string StatusLabel(ClassStatus s) => ClassSessionService.StatusLabel(s);

    public static string StampClass(ClassStatus s) => s switch
    {
        ClassStatus.Conducted => "is-open",
        ClassStatus.TeacherAbsent or ClassStatus.TeacherCancelled => "is-closed",
        ClassStatus.SchoolCancelled => "is-published",
        ClassStatus.Rescheduled => "is-draft",
        _ => "is-pending"
    };

    public static string StatusIcon(ClassStatus s) => s switch
    {
        ClassStatus.Conducted => "circle-check",
        ClassStatus.TeacherAbsent => "user-x",
        ClassStatus.TeacherCancelled => "circle-x",
        ClassStatus.SchoolCancelled => "calendar-off",
        ClassStatus.Rescheduled => "repeat",
        _ => "circle-dashed"
    };

    public static string OriginLabel(ClassOrigin o) => o switch
    {
        ClassOrigin.OneOff => "One-off",
        ClassOrigin.Replacement => "Replacement",
        _ => "Weekly"
    };

    protected async Task LoadTeachersAsync() => Teachers = await Sessions.TeachersAsync();

    protected string? ValidTeacher(string? id) =>
        id != null && Teachers.Any(t => t.Id == id) ? id : null;

    protected IActionResult Back(string page, object? route = null) => RedirectToPage(page, route);
}
