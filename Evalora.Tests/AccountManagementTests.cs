using System.Net;
using Evalora.Models;
using Evalora.Services.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Evalora.Tests.TestStaff;

namespace Evalora.Tests;

// Super Admin hierarchy, invitations, sessions and account settings (email delivery off).
public class AccountManagementTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public AccountManagementTests(EvaloraFactory factory) => _factory = factory;

    private async Task<ApplicationUser> SuperAdminAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return Assert.Single(await users.GetUsersInRoleAsync(Roles.SuperAdmin));
    }

    [Fact]
    public async Task Bootstrap_makes_the_initial_admin_the_only_super_admin()
    {
        var super = await SuperAdminAsync();
        Assert.Equal("admin@example.test", super.Email);
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.IsInRoleAsync(super, Roles.Admin));
    }

    [Fact]
    public async Task Only_the_super_admin_reaches_administration_pages()
    {
        var admin = await CreateAsync(_factory, "Plain Admin", Roles.Admin);
        var adminClient = await SignInAsync(_factory, admin.UserName!);
        var superClient = await SignInSuperAdminAsync(_factory);
        foreach (var path in new[] { "/Admin/Admins", "/Admin/Admins/Add", "/Admin/Activity", "/Admin/Settings" })
        {
            Assert.True(IsAccessDenied(await adminClient.GetAsync(path)), $"admin reached {path}");
            Assert.Equal(HttpStatusCode.OK, (await superClient.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/Admin/Teachers")).StatusCode);
    }

    [Fact]
    public async Task Admins_cannot_manage_other_admins_or_the_super_admin()
    {
        var admin = await CreateAsync(_factory, "Admin One", Roles.Admin);
        var other = await CreateAsync(_factory, "Admin Two", Roles.Admin);
        var teacherAdmin = await CreateAsync(_factory, "Teacher And Admin", Roles.Teacher, Roles.Admin);
        var super = await SuperAdminAsync();
        var client = await SignInAsync(_factory, admin.UserName!);

        foreach (var target in new[] { other.Id, teacherAdmin.Id, super.Id, admin.Id })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Admin/Teachers/Edit/{target}")).StatusCode);
        }

        // Posting the deactivate handler directly is refused as well (no IDOR through the teacher editor).
        var response = await PostFormAsync(client, "/Admin/Teachers", new() { ["active"] = "false" },
            $"/Admin/Teachers/Edit/{other.Id}?handler=SetActive");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.True((await db.Users.SingleAsync(u => u.Id == other.Id)).IsActive);

        // The Super Admin can't be edited, even by the Super Admin, through the admin editor.
        var superClient = await SignInSuperAdminAsync(_factory);
        Assert.Equal(HttpStatusCode.NotFound, (await superClient.GetAsync($"/Admin/Admins/Edit/{super.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await superClient.GetAsync($"/Admin/Admins/Edit/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task Admin_can_edit_a_teacher_but_never_sees_a_password()
    {
        var admin = await CreateAsync(_factory, "Editing Admin", Roles.Admin);
        var teacher = await CreateAsync(_factory, "Editable Teacher", Roles.Teacher);
        var client = await SignInAsync(_factory, admin.UserName!);
        var html = await (await client.GetAsync($"/Admin/Teachers/Edit/{teacher.Id}")).Content.ReadAsStringAsync();
        Assert.Contains("Editable Teacher", html);
        Assert.DoesNotContain(teacher.PasswordHash!, html);
        Assert.DoesNotContain("type=\"password\"", html);
    }

    [Fact]
    public async Task Invitations_are_hashed_replaced_and_single_use()
    {
        var super = await SuperAdminAsync();
        var email = $"invitee-{Guid.NewGuid():N}@example.test";
        IssuedLink first, second;
        using (var scope = _factory.Services.CreateScope())
        {
            var staff = scope.ServiceProvider.GetRequiredService<StaffAccounts>();
            first = await staff.IssueInvitationAsync(InvitationKind.Invite, Roles.Admin, email, "Invited Person", null, super.Id, sendEmail: false);
            second = await staff.IssueInvitationAsync(InvitationKind.Invite, Roles.Admin, email, "Invited Person", null, super.Id, sendEmail: false);
        }
        Assert.False(first.Emailed);
        var firstToken = Fragment(first.Url)["token"];
        var secondToken = Fragment(second.Url)["token"];
        Assert.True(firstToken.Length >= 40);
        Assert.NotEqual(firstToken, secondToken);

        await using (var db = _factory.CreateDbContext())
        {
            var rows = await db.AccountInvitations.Where(i => i.Email == email).OrderBy(i => i.Id).ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.Equal(AccountTokens.Hash(firstToken), rows[0].TokenHash);
            Assert.DoesNotContain(rows, r => r.TokenHash.Contains(firstToken) || r.TokenHash.Contains(secondToken));
            Assert.NotNull(rows[0].RevokedAt);   // reissuing revoked the first link
            Assert.Null(rows[1].RevokedAt);
            // Tokens never reach the activity log.
            Assert.False(await db.AdminActivities.AnyAsync(a => a.Summary.Contains(firstToken) || a.Summary.Contains(secondToken)));
        }

        var client = NewClient(_factory);
        var stale = await Activate(client, firstToken, "inviteduser" + Guid.NewGuid().ToString("N")[..6]);
        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Contains("This link didn", await stale.Content.ReadAsStringAsync());

        var username = "invited" + Guid.NewGuid().ToString("N")[..6];
        var ok = await Activate(client, secondToken, username);
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var created = await users.FindByNameAsync(username);
            Assert.NotNull(created);
            Assert.True(await users.IsInRoleAsync(created!, Roles.Admin));
            Assert.False(await users.IsInRoleAsync(created!, Roles.SuperAdmin));
            Assert.Equal(email, created!.Email);
        }

        var reuse = await Activate(NewClient(_factory), secondToken, "another" + Guid.NewGuid().ToString("N")[..6]);
        Assert.Contains("This link didn", await reuse.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> Activate(HttpClient client, string token, string username) =>
        PostFormAsync(client, "/Identity/Account/Activate", new()
        {
            ["Token"] = token,
            ["Input.Username"] = username,
            ["Input.DisplayName"] = "Invited Person",
            ["Input.Password"] = "Invited12345",
            ["Input.ConfirmPassword"] = "Invited12345"
        });

    [Fact]
    public async Task Signing_out_other_sessions_ends_them_on_their_next_request()
    {
        var teacher = await CreateAsync(_factory, "Two Browsers", Roles.Teacher);
        var phone = await SignInAsync(_factory, teacher.UserName!);
        var laptop = await SignInAsync(_factory, teacher.Email!);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/Teacher")).StatusCode);

        var response = await PostFormAsync(laptop, "/Identity/Account/Manage/Sessions", new(),
            "/Identity/Account/Manage/Sessions?handler=RevokeOthers");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        Assert.True(IsSignInRedirect(await phone.GetAsync("/Teacher")), "other session still signed in");
        Assert.Equal(HttpStatusCode.OK, (await laptop.GetAsync("/Teacher")).StatusCode);
    }

    [Fact]
    public async Task Signing_out_revokes_the_session_server_side()
    {
        var teacher = await CreateAsync(_factory, "Logs Out", Roles.Teacher);
        var client = await SignInAsync(_factory, teacher.UserName!);
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(1, await db.UserSessions.CountAsync(s => s.UserId == teacher.Id && s.RevokedAt == null));
        var logout = await PostFormAsync(client, "/Teacher", new(), "/Identity/Account/Logout");
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(0, await db.UserSessions.CountAsync(s => s.UserId == teacher.Id && s.RevokedAt == null));
    }

    [Fact]
    public async Task Password_change_requires_the_current_password()
    {
        var teacher = await CreateAsync(_factory, "Changes Password", Roles.Teacher);
        var client = await SignInAsync(_factory, teacher.UserName!);
        const string page = "/Identity/Account/Manage/Security";

        var wrong = await PostFormAsync(client, page, new()
        {
            ["Input.CurrentPassword"] = "NotMyPassword1",
            ["Input.NewPassword"] = "BrandNewPass123",
            ["Input.ConfirmPassword"] = "BrandNewPass123"
        }, page + "?handler=ChangePassword");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await SignInRaw(teacher.UserName!, Password)).StatusCode);

        var right = await PostFormAsync(client, page, new()
        {
            ["Input.CurrentPassword"] = Password,
            ["Input.NewPassword"] = "BrandNewPass123",
            ["Input.ConfirmPassword"] = "BrandNewPass123"
        }, page + "?handler=ChangePassword");
        Assert.Equal(HttpStatusCode.Redirect, right.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInRaw(teacher.UserName!, Password)).StatusCode); // old password rejected (form shown again)
        Assert.Equal(HttpStatusCode.Redirect, (await SignInRaw(teacher.UserName!, "BrandNewPass123")).StatusCode);
        // The changing browser stays signed in.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Teacher")).StatusCode);
    }

    private Task<HttpResponseMessage> SignInRaw(string login, string password) =>
        PostFormAsync(NewClient(_factory), "/Identity/Account/Login", new() { ["Input.Login"] = login, ["Input.Password"] = password });

    [Fact]
    public async Task Usernames_must_be_unique_and_well_formed()
    {
        var first = await CreateAsync(_factory, "First Teacher", Roles.Teacher);
        var second = await CreateAsync(_factory, "Second Teacher", Roles.Teacher);
        var client = await SignInAsync(_factory, second.UserName!);
        const string page = "/Identity/Account/Manage";

        foreach (var bad in new[] { first.UserName!, first.UserName!.ToUpperInvariant(), "a", "has space", first.Email! })
        {
            var response = await PostFormAsync(client, page, new()
            {
                ["Input.DisplayName"] = "Second Teacher",
                ["Input.Username"] = bad
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        await using (var db = _factory.CreateDbContext())
            Assert.Equal(second.UserName, (await db.Users.SingleAsync(u => u.Id == second.Id)).UserName);

        var check = await client.GetStringAsync($"{page}?handler=CheckUsername&value={first.UserName}");
        Assert.Contains("false", check);

        var fresh = "second." + Guid.NewGuid().ToString("N")[..6];
        var saved = await PostFormAsync(client, page, new()
        {
            ["Input.DisplayName"] = "Second Teacher",
            ["Input.Username"] = fresh,
            ["Input.Phone"] = "+66 81 234 5678"
        });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        await using var check2 = _factory.CreateDbContext();
        var updated = await check2.Users.SingleAsync(u => u.Id == second.Id);
        Assert.Equal(fresh, updated.UserName);
        Assert.Equal(second.Email, updated.Email); // username and email stay separate
    }

    [Theory]
    [InlineData("/Identity/Account/Register")]
    [InlineData("/Identity/Account/Manage/PersonalData")]
    [InlineData("/Identity/Account/Manage/TwoFactorAuthentication")]
    [InlineData("/Identity/Account/ExternalLogin")]
    public async Task Unused_identity_pages_are_not_reachable(string path)
    {
        var response = await NewClient(_factory).GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Without_email_delivery_self_service_email_change_is_refused()
    {
        var teacher = await CreateAsync(_factory, "No Mail", Roles.Teacher);
        var client = await SignInAsync(_factory, teacher.UserName!);
        const string page = "/Identity/Account/Manage/Email";
        var html = await client.GetStringAsync(page);
        Assert.Contains(teacher.Email!, html);
        Assert.DoesNotContain($"value=\"{teacher.Email}\"", html); // the new-email field starts empty

        await PostFormAsync(client, page, new()
        {
            ["Input.NewEmail"] = "changed@example.test",
            ["Input.CurrentPassword"] = Password
        }, page + "?handler=Change");
        await using var db = _factory.CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Id == teacher.Id);
        Assert.Equal(teacher.Email, user.Email);
        Assert.Null(user.PendingEmail);
    }

    [Fact]
    public async Task Theme_preference_is_saved_to_the_account()
    {
        var teacher = await CreateAsync(_factory, "Likes Dark", Roles.Teacher);
        var client = await SignInAsync(_factory, teacher.UserName!);
        var html = await client.GetStringAsync("/Identity/Account/Manage/Preferences");
        var token = StudentFlow.ExtractToken(html);
        var request = new HttpRequestMessage(HttpMethod.Post, "/Identity/Account/Manage/Preferences?handler=Theme")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["theme"] = "dark" })
        };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, $"theme save returned {(int)response.StatusCode}");
        Assert.Contains("name=\"ev-theme-server\" content=\"dark\"", await client.GetStringAsync("/Teacher"));
    }

    [Fact]
    public async Task Deactivating_a_teacher_ends_their_sessions_and_blocks_sign_in()
    {
        var admin = await CreateAsync(_factory, "Deactivating Admin", Roles.Admin);
        var teacher = await CreateAsync(_factory, "Leaving Teacher", Roles.Teacher);
        var teacherClient = await SignInAsync(_factory, teacher.UserName!);
        var adminClient = await SignInAsync(_factory, admin.UserName!);
        var response = await PostFormAsync(adminClient, $"/Admin/Teachers/Edit/{teacher.Id}", new() { ["active"] = "false" },
            $"/Admin/Teachers/Edit/{teacher.Id}?handler=SetActive");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(IsSignInRedirect(await teacherClient.GetAsync("/Teacher")));
        Assert.Equal(HttpStatusCode.OK, (await SignInRaw(teacher.UserName!, Password)).StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.True(await db.AdminActivities.AnyAsync(a => a.Action == "account.deactivate" && a.TargetId == teacher.Id));
    }
}
