using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Areas.Admin.Pages.Activity;

[Authorize(Roles = Roles.SuperAdmin)]
public class IndexModel : PageModel
{
    private const int PageSize = 50;
    private readonly EvaloraDbContext _db;

    public IndexModel(EvaloraDbContext db) => _db = db;

    public record Row(DateTime At, string Actor, string ActorUserName, string Action, string Summary);

    public List<Row> Rows { get; private set; } = new();
    public int PageNumber { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public int Total { get; private set; }
    public string? Area { get; private set; }

    public static readonly (string Key, string Label)[] Areas =
    {
        ("account", "Accounts"),
        ("invitation", "Invitations"),
        ("activation", "Activations"),
        ("admin", "Administrator access"),
        ("settings", "System settings"),
    };

    public async Task OnGetAsync(int p = 1, string? area = null)
    {
        Area = Areas.Any(a => a.Key == area) ? area : null;
        var query = _db.AdminActivities.AsNoTracking();
        if (Area != null) query = query.Where(a => a.Action.StartsWith(Area + "."));
        Total = await query.CountAsync();
        TotalPages = Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
        PageNumber = Math.Clamp(p, 1, TotalPages);
        Rows = await query
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Skip((PageNumber - 1) * PageSize).Take(PageSize)
            .Select(a => new Row(a.CreatedAt, a.Actor!.FullName, a.Actor.UserName ?? "", a.Action, a.Summary))
            .ToListAsync();
    }

    public static string ActionLabel(string action) => action switch
    {
        "account.create" => "Account created",
        "account.update" => "Profile changed",
        "account.email-requested" => "Email change requested",
        "account.email-changed" => "Email changed",
        "account.reset-link" => "Reset link created",
        "account.deactivate" => "Deactivated",
        "account.reactivate" => "Reactivated",
        "account.delete" => "Account deleted",
        "invitation.create" => "Invitation sent",
        "invitation.revoke" => "Link revoked",
        "invitation.accept" => "Invitation accepted",
        "activation.create" => "Activation link",
        "activation.complete" => "Account activated",
        "admin.revoke" => "Admin access removed",
        "settings.update" => "Settings changed",
        _ => action
    };
}
