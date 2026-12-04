using Evalora.Models;
using Evalora.Services.Onboarding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Pages;

/// <summary>
/// Help and tours: lists the tours for the user's roles with their status,
/// and records finished or skipped tours (called by tour.js).
/// </summary>
[Authorize(Roles = "Admin,Teacher")]
public class HelpModel : PageModel
{
    private readonly TourProgressService _progress;
    private readonly UserManager<ApplicationUser> _users;

    public HelpModel(TourProgressService progress, UserManager<ApplicationUser> users)
    {
        _progress = progress;
        _users = users;
    }

    public IReadOnlyList<Tour> Tours { get; private set; } = [];
    public Dictionary<string, UserTourProgress> Progress { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Tours = TourCatalog.For(User);
        var userId = _users.GetUserId(User)!;
        Progress = await _progress.GetAsync(userId, Tours);
    }

    /// <summary>POST /Help?handler=Record  tour=admin&amp;outcome=completed|skipped</summary>
    public async Task<IActionResult> OnPostRecordAsync(string? tour, string? outcome)
    {
        var t = TourCatalog.For(User).FirstOrDefault(x => x.Key == tour);
        if (t is null) return NotFound();
        if (outcome is not ("completed" or "skipped")) return BadRequest();
        var userId = _users.GetUserId(User);
        if (userId is null) return Unauthorized();
        await _progress.RecordAsync(userId, t, outcome == "completed");
        return new NoContentResult();
    }
}
