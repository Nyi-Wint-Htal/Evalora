using System.ComponentModel.DataAnnotations;
using Evalora.Data;
using Evalora.Models;
using Evalora.Services;
using Evalora.Services.Accounts;
using Evalora.Services.Teaching;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Settings;

[Authorize(Roles = Roles.SuperAdmin)]
public class IndexModel : PageModel
{
    private readonly EvaloraDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ActivityLog _log;
    private readonly IAppEmailSender _email;
    private readonly TimeProvider _time;

    private readonly UnassignedSubmissions _unassigned;

    public IndexModel(EvaloraDbContext db, UserManager<ApplicationUser> users, ActivityLog log, IAppEmailSender email, TimeProvider time,
        UnassignedSubmissions unassigned)
    {
        _unassigned = unassigned;
        _db = db;
        _users = users;
        _log = log;
        _email = email;
        _time = time;
    }

    public bool EmailConfigured => _email.IsConfigured;
    public string EmailProvider => _email.Provider;
    public string? MyEmail { get; private set; }
    public List<(string Id, string Label)> Zones { get; private set; } = new();
    public DateTime? UpdatedAt { get; private set; }

    /// <summary>Attempts without a class (made before class codes), for the clean-up card.</summary>
    public UnassignedSubmissions.Counts Unassigned { get; private set; } = new(0, 0);

    public const string DeleteWord = "DELETE";
    public string? UpdatedBy { get; private set; }

    [BindProperty]
    [Required(ErrorMessage = "Choose the school's time zone.")]
    [Display(Name = "School time zone")]
    public string TimeZone { get; set; } = Models.SystemSettings.DefaultTimeZone;

    [BindProperty]
    [Range(1, 30, ErrorMessage = "Choose between 1 and 30 days.")]
    [Display(Name = "Invitation and activation links expire after")]
    public int InvitationDays { get; set; } = 7;

    public async Task OnGetAsync()
    {
        var s = await LoadSettingsAsync();
        TimeZone = s.SchoolTimeZone;
        InvitationDays = s.InvitationValidityDays;
        await LoadAsync(s);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var s = await LoadSettingsAsync();
        if (!SchoolClock.IsValidZone(TimeZone)) ModelState.AddModelError(nameof(TimeZone), "Choose a time zone from the list.");
        if (!ModelState.IsValid)
        {
            await LoadAsync(s);
            return Page();
        }

        var changes = new List<string>();
        if (s.SchoolTimeZone != TimeZone) changes.Add($"school time zone from {s.SchoolTimeZone} to {TimeZone}");
        if (s.InvitationValidityDays != InvitationDays) changes.Add($"link validity from {s.InvitationValidityDays} to {InvitationDays} days");
        if (changes.Count == 0)
        {
            TempData["SuccessMessage"] = "No changes to save.";
            return RedirectToPage();
        }

        s.SchoolTimeZone = TimeZone;
        s.InvitationValidityDays = InvitationDays;
        s.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        s.UpdatedById = _users.GetUserId(User);
        _log.Add(s.UpdatedById!, "settings.update", "System", "1", "Changed " + string.Join(" and ", changes) + ".");
        await _db.SaveChangesAsync();
        TempData["SuccessMessage"] = "System settings saved.";
        return RedirectToPage();
    }

    /// <summary>Sends a test message to the signed-in Super Admin's own address.</summary>
    public async Task<IActionResult> OnPostTestEmailAsync(CancellationToken cancellationToken)
    {
        var me = await _users.GetUserAsync(User);
        if (!_email.IsConfigured || me?.Email is not string to)
        {
            TempData["ErrorMessage"] = "Email isn't configured, so no test message was sent.";
            return RedirectToPage();
        }

        var sent = await _email.SendAsync(to, "Evalora test email",
            $"Hello {me.FullName},\n\n" +
            $"This is a test message from Evalora, sent with {_email.Provider} at {_time.GetUtcNow():d MMMM yyyy, HH:mm} UTC. " +
            "Email delivery is working.\n\n" +
            "You can ignore this email.", cancellationToken);
        _log.Add(me.Id, "settings.test-email", "System", "1",
            sent ? "Sent a test email." : "A test email could not be sent.");
        await _db.SaveChangesAsync(cancellationToken);
        TempData[sent ? "SuccessMessage" : "ErrorMessage"] = sent
            ? $"Test email sent to {to}. It can take a minute to arrive; check spam if it doesn't."
            : $"{_email.Provider} didn't accept the test email. The application log names the reason (for example, an unverified sending domain).";
        return RedirectToPage();
    }

    /// <summary>Permanently deletes every attempt without a class, after the admin typed the confirmation word.</summary>
    public async Task<IActionResult> OnPostDeleteUnassignedAsync(int expectedTotal, string? confirmWord)
    {
        if (!string.Equals(confirmWord?.Trim(), DeleteWord, StringComparison.Ordinal))
        {
            TempData["ErrorMessage"] = $"Nothing was deleted. Type {DeleteWord} in capitals to confirm.";
            return RedirectToPage(null, null, null, "cleanup-title");
        }
        var (outcome, counts) = await _unassigned.DeleteAllAsync(_users.GetUserId(User)!, expectedTotal);
        TempData[outcome == UnassignedSubmissions.Outcome.Deleted ? "SuccessMessage" : "ErrorMessage"] = outcome switch
        {
            UnassignedSubmissions.Outcome.Deleted =>
                $"Deleted {counts.Submitted} submitted and {counts.Unfinished} unfinished attempt{(counts.Total == 1 ? "" : "s")} made without a class code.",
            UnassignedSubmissions.Outcome.NothingToDelete => "There are no attempts without a class to delete.",
            _ => $"Nothing was deleted: the number of attempts without a class changed to {counts.Total}. Check the new number and confirm again."
        };
        return RedirectToPage(null, null, null, "cleanup-title");
    }

    private async Task<Models.SystemSettings> LoadSettingsAsync() =>
        await _db.SystemSettings.FirstOrDefaultAsync(x => x.Id == Models.SystemSettings.SingletonId)
        ?? throw new InvalidOperationException("The system settings row is missing.");

    private async Task LoadAsync(Models.SystemSettings s)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        Zones = TimeZoneInfo.GetSystemTimeZones()
            .Where(z => z.Id.Contains('/') || z.Id == "UTC")
            .OrderBy(z => z.GetUtcOffset(now)).ThenBy(z => z.Id)
            .Select(z =>
            {
                var o = z.GetUtcOffset(now);
                return (z.Id, $"(UTC{(o < TimeSpan.Zero ? "-" : "+")}{o:hh\\:mm}) {z.Id.Replace('_', ' ')}");
            })
            .ToList();
        if (!Zones.Any(z => z.Id == TimeZone)) Zones.Insert(0, (TimeZone, TimeZone));
        MyEmail = (await _users.GetUserAsync(User))?.Email;
        Unassigned = await _unassigned.CountAsync();
        UpdatedAt = s.UpdatedAt;
        if (s.UpdatedById != null) UpdatedBy = (await _users.FindByIdAsync(s.UpdatedById))?.FullName;
    }
}
