using Evalora.Data;
using Evalora.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Evalora.Services.Accounts;

/// <summary>A single-use link created by an administrator. Shown once; never stored or logged in plain form.</summary>
public record IssuedLink(string Url, DateTime ExpiresAt, bool Emailed, string Purpose, string RecipientName, string RecipientEmail);

public enum EmailChangeOutcome { Unchanged, Invalid, Taken, VerificationSent, SendFailed, ChangedUnverified }

/// <summary>
/// Administrative account operations shared by the Teachers and Admins
/// pages. Callers authorize the actor and the target first; this class
/// enforces data rules and records every change in the activity log.
/// </summary>
public class StaffAccounts
{
    private readonly EvaloraDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly AccountEmails _emails;
    private readonly SessionService _sessions;
    private readonly ActivityLog _log;
    private readonly TimeProvider _time;

    public StaffAccounts(EvaloraDbContext db, UserManager<ApplicationUser> users, AccountEmails emails,
        SessionService sessions, ActivityLog log, TimeProvider time)
    {
        _db = db;
        _users = users;
        _emails = emails;
        _sessions = sessions;
        _log = log;
        _time = time;
    }

    public bool CanSend => _emails.CanSend;
    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>True if no other account uses the address (as email or username) and no open invitation is waiting for it.</summary>
    public async Task<bool> IsEmailFreeAsync(string email, string? exceptUserId = null)
    {
        var normalizedEmail = _users.NormalizeEmail(email.Trim());
        var normalizedName = _users.NormalizeName(email.Trim());
        var usedByUser = await _users.Users.AnyAsync(u => u.Id != exceptUserId &&
            (u.NormalizedEmail == normalizedEmail || u.NormalizedUserName == normalizedName));
        if (usedByUser) return false;
        var now = Now;
        return !await _db.AccountInvitations.AnyAsync(i => i.NormalizedEmail == normalizedEmail &&
            i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now &&
            (exceptUserId == null || i.UserId != exceptUserId));
    }

    public async Task<int> InvitationValidityDaysAsync() =>
        await _db.SystemSettings.Select(s => s.InvitationValidityDays).FirstOrDefaultAsync() is int d and > 0 ? d : 7;

    /// <summary>
    /// Creates an invitation (no account yet) or an activation (for an
    /// account created without a password). Any open invitation for the same
    /// address is revoked first, so at most one link works at a time.
    /// </summary>
    public async Task<IssuedLink> IssueInvitationAsync(InvitationKind kind, string role, string email, string fullName,
        ApplicationUser? user, string actorId, bool sendEmail)
    {
        var now = Now;
        var normalizedEmail = _users.NormalizeEmail(email.Trim())!;
        await _db.AccountInvitations
            .Where(i => i.NormalizedEmail == normalizedEmail && i.AcceptedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.RevokedAt, now));

        var token = AccountTokens.Create();
        var invitation = new AccountInvitation
        {
            Kind = kind,
            Role = role,
            Email = email.Trim(),
            NormalizedEmail = normalizedEmail,
            FullName = fullName.Trim(),
            UserId = user?.Id,
            TokenHash = AccountTokens.Hash(token),
            CreatedAt = now,
            ExpiresAt = now.AddDays(await InvitationValidityDaysAsync()),
            CreatedById = actorId
        };
        var url = _emails.ActivationLink(token);
        var emailed = false;
        if (sendEmail && CanSend)
        {
            var actor = await _users.FindByIdAsync(actorId);
            emailed = await _emails.SendInvitationAsync(invitation.Email, invitation.FullName ?? "", role, url,
                invitation.ExpiresAt, actor?.FullName ?? "An administrator");
        }
        invitation.DeliveredByEmail = emailed;
        _db.AccountInvitations.Add(invitation);
        _log.Add(actorId, kind == InvitationKind.Invite ? "invitation.create" : "activation.create", role, user?.Id ?? invitation.Email,
            $"{(kind == InvitationKind.Invite ? "Invited" : "Issued an activation link for")} {invitation.FullName} <{invitation.Email}> as {RoleLabel(role)}" +
            (emailed ? " (emailed)." : " (link shared manually)."));
        await _db.SaveChangesAsync();
        return new IssuedLink(url, invitation.ExpiresAt, emailed,
            kind == InvitationKind.Invite ? "invitation" : "activation", invitation.FullName ?? "", invitation.Email);
    }

    public async Task<bool> RevokeInvitationAsync(int id, string actorId, string? role = null)
    {
        var invitation = await _db.AccountInvitations.FirstOrDefaultAsync(i => i.Id == id && (role == null || i.Role == role));
        if (invitation is null || !invitation.IsPending(Now)) return false;
        invitation.RevokedAt = Now;
        _log.Add(actorId, "invitation.revoke", invitation.Role, invitation.UserId ?? invitation.Email,
            $"Revoked the {(invitation.Kind == InvitationKind.Invite ? "invitation" : "activation link")} for {invitation.Email}.");
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>Creates an active account with no password. The person sets one through an activation link.</summary>
    public async Task<(ApplicationUser? User, IdentityResult Result)> CreatePendingAccountAsync(
        string role, string displayName, string username, string email, string? phone, string actorId)
    {
        var user = new ApplicationUser
        {
            UserName = username.Trim(),
            Email = email.Trim(),
            FullName = displayName.Trim(),
            PhoneNumber = PhoneRules.Normalize(phone),
            EmailConfirmed = false,
            IsActive = true
        };

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var result = await _users.CreateAsync(user);
        if (!result.Succeeded) return (null, result);
        result = await _users.AddToRoleAsync(user, role);
        if (!result.Succeeded) return (null, result);
        _log.Add(actorId, "account.create", role, user.Id, $"Created the {RoleLabel(role)} account {user.FullName} (@{user.UserName}).");
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (user, result);
    }

    public bool HasPassword(ApplicationUser user) => !string.IsNullOrEmpty(user.PasswordHash);

    public Task<AccountInvitation?> OpenActivationAsync(string userId)
    {
        var now = Now;
        return _db.AccountInvitations.AsNoTracking()
            .Where(i => i.UserId == userId && i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .OrderByDescending(i => i.CreatedAt)
            .FirstOrDefaultAsync();
    }

    /// <summary>Single-use password reset link (Identity token, 24 hours).</summary>
    public async Task<IssuedLink> CreateResetLinkAsync(ApplicationUser target, string actorId, bool sendEmail)
    {
        var token = await _users.GeneratePasswordResetTokenAsync(target);
        var url = _emails.PasswordResetLink(target.Id, token);
        var emailed = sendEmail && CanSend && await _emails.SendPasswordResetAsync(target, url);
        await _log.RecordAsync(actorId, "account.reset-link", await RoleOfAsync(target), target.Id,
            $"Created a password reset link for {target.FullName} (@{target.UserName})" + (emailed ? " and emailed it." : " to share manually."));
        return new IssuedLink(url, Now.AddHours(24), emailed, "reset", target.FullName, target.Email ?? "");
    }

    public async Task<IdentityResult> UpdateProfileAsync(ApplicationUser target, string displayName, string username, string? phone, string actorId)
    {
        var changes = new List<string>();
        username = username.Trim();
        if (!string.Equals(username, target.UserName, StringComparison.Ordinal))
        {
            var result = await _users.SetUserNameAsync(target, username);
            if (!result.Succeeded) return result;
            changes.Add($"username to @{username}");
            await _sessions.RevokeAllAsync(target.Id, "Username changed by an administrator");
        }
        var name = displayName.Trim();
        if (name != target.FullName) changes.Add($"display name to \"{name}\"");
        var normalizedPhone = PhoneRules.Normalize(phone);
        if (normalizedPhone != target.PhoneNumber) changes.Add(normalizedPhone is null ? "removed the phone number" : "phone number");
        target.FullName = name;
        target.PhoneNumber = normalizedPhone;
        var update = await _users.UpdateAsync(target);
        if (update.Succeeded && changes.Count > 0)
        {
            await _log.RecordAsync(actorId, "account.update", await RoleOfAsync(target), target.Id,
                $"Changed {target.FullName}'s " + string.Join(", ", changes) + ".");
        }
        return update;
    }

    /// <summary>
    /// With email delivery: sends a confirmation link to the new address and
    /// changes nothing until it is opened. Without email delivery: changes
    /// the address immediately and marks it unverified, so it is never
    /// presented as verified.
    /// </summary>
    public async Task<EmailChangeOutcome> ChangeEmailAsync(ApplicationUser target, string newEmail, string actorId)
    {
        newEmail = newEmail.Trim();
        if (string.Equals(newEmail, target.Email, StringComparison.OrdinalIgnoreCase)) return EmailChangeOutcome.Unchanged;
        if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(newEmail)) return EmailChangeOutcome.Invalid;
        if (!await IsEmailFreeAsync(newEmail, target.Id)) return EmailChangeOutcome.Taken;
        var role = await RoleOfAsync(target);

        if (CanSend)
        {
            var token = await _users.GenerateChangeEmailTokenAsync(target, newEmail);
            if (!await _emails.SendEmailChangeAsync(target, newEmail, _emails.EmailChangeLink(target.Id, newEmail, token)))
                return EmailChangeOutcome.SendFailed;
            target.PendingEmail = newEmail;
            target.PendingEmailRequestedAt = Now;
            await _users.UpdateAsync(target);
            await _log.RecordAsync(actorId, "account.email-requested", role, target.Id,
                $"Requested an email change for {target.FullName} to {newEmail} (waiting for confirmation).");
            return EmailChangeOutcome.VerificationSent;
        }

        var oldEmail = target.Email;
        var usernameWasEmail = string.Equals(target.UserName, oldEmail, StringComparison.OrdinalIgnoreCase);
        await _users.SetEmailAsync(target, newEmail); // also sets EmailConfirmed = false and a new security stamp
        if (usernameWasEmail) await _users.SetUserNameAsync(target, newEmail);
        target.PendingEmail = null;
        target.PendingEmailRequestedAt = null;
        await _users.UpdateAsync(target);
        await _sessions.RevokeAllAsync(target.Id, "Email changed by an administrator");
        await _log.RecordAsync(actorId, "account.email-changed", role, target.Id,
            $"Changed {target.FullName}'s email from {oldEmail} to {newEmail} without verification (email delivery isn't set up).");
        return EmailChangeOutcome.ChangedUnverified;
    }

    /// <summary>Deactivation signs the person out everywhere at once.</summary>
    public async Task SetActiveAsync(ApplicationUser target, bool active, string actorId)
    {
        target.IsActive = active;
        await _users.UpdateAsync(target);
        if (!active)
        {
            await _users.UpdateSecurityStampAsync(target);
            await _sessions.RevokeAllAsync(target.Id, "Account deactivated");
        }
        await _log.RecordAsync(actorId, active ? "account.reactivate" : "account.deactivate", await RoleOfAsync(target), target.Id,
            $"{(active ? "Reactivated" : "Deactivated")} {target.FullName} (@{target.UserName}).");
    }

    public async Task<string> RoleOfAsync(ApplicationUser user) =>
        await _users.IsInRoleAsync(user, Roles.SuperAdmin) ? Roles.SuperAdmin
        : await _users.IsInRoleAsync(user, Roles.Admin) ? Roles.Admin
        : await _users.IsInRoleAsync(user, Roles.Teacher) ? Roles.Teacher : "User";

    public static string RoleLabel(string role) => role switch
    {
        Roles.SuperAdmin => "Super Admin",
        Roles.Admin => "administrator",
        Roles.Teacher => "teacher",
        _ => role
    };
}
