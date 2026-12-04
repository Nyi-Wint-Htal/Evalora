using System.Net;
using Evalora.Models;
using Microsoft.EntityFrameworkCore;
using static Evalora.Tests.TestStaff;

namespace Evalora.Tests;

// Flows that need email delivery, with outgoing mail captured by a fake sender.
public class EmailFlowTests : IClassFixture<EmailEnabledFactory>
{
    private readonly EmailEnabledFactory _factory;

    public EmailFlowTests(EmailEnabledFactory factory) => _factory = factory;

    [Fact]
    public async Task Email_change_applies_only_after_the_link_is_opened_and_only_once()
    {
        var teacher = await CreateAsync(_factory, "Moves Mailbox", Roles.Teacher);
        var oldEmail = teacher.Email!;
        var newEmail = $"new-{Guid.NewGuid():N}@example.test";
        var client = await SignInAsync(_factory, teacher.UserName!);
        const string page = "/Identity/Account/Manage/Email";

        // Wrong password: nothing happens.
        await PostFormAsync(client, page, new() { ["Input.NewEmail"] = newEmail, ["Input.CurrentPassword"] = "WrongPass123" }, page + "?handler=Change");
        await using (var db = _factory.CreateDbContext())
            Assert.Null((await db.Users.SingleAsync(u => u.Id == teacher.Id)).PendingEmail);

        var response = await PostFormAsync(client, page, new() { ["Input.NewEmail"] = newEmail, ["Input.CurrentPassword"] = Password }, page + "?handler=Change");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            var pending = await db.Users.SingleAsync(u => u.Id == teacher.Id);
            Assert.Equal(oldEmail, pending.Email);       // unchanged until verified
            Assert.Equal(newEmail, pending.PendingEmail);
        }

        var link = FakeEmailSender.LinkIn(_factory.Email.Last(newEmail));
        Assert.Contains("/Identity/Account/ConfirmEmailChange#", link);
        var f = Fragment(link);

        // A tampered address is refused.
        var tampered = await PostFormAsync(NewClient(_factory), "/Identity/Account/ConfirmEmailChange",
            new() { ["uid"] = f["uid"], ["email"] = "attacker@example.test", ["token"] = f["token"] });
        Assert.Contains("didn", await tampered.Content.ReadAsStringAsync());

        var confirm = await PostFormAsync(NewClient(_factory), "/Identity/Account/ConfirmEmailChange",
            new() { ["uid"] = f["uid"], ["email"] = f["email"], ["token"] = f["token"] });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            var changed = await db.Users.SingleAsync(u => u.Id == teacher.Id);
            Assert.Equal(newEmail, changed.Email);
            Assert.True(changed.EmailConfirmed);
            Assert.Null(changed.PendingEmail);
            Assert.Equal(teacher.UserName, changed.UserName); // username kept separate from email
        }
        Assert.Contains(_factory.Email.Sent, m => m.To == oldEmail && m.Body.Contains(newEmail)); // old address told

        // The same link can't be used twice.
        var again = await PostFormAsync(NewClient(_factory), "/Identity/Account/ConfirmEmailChange",
            new() { ["uid"] = f["uid"], ["email"] = f["email"], ["token"] = f["token"] });
        Assert.Contains("didn", await again.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Password_reset_link_works_once_and_ends_other_sessions()
    {
        var teacher = await CreateAsync(_factory, "Forgot Password", Roles.Teacher);
        var signedIn = await SignInAsync(_factory, teacher.UserName!);

        var forgot = await PostFormAsync(NewClient(_factory), "/Identity/Account/ForgotPassword", new() { ["Login"] = teacher.UserName! });
        Assert.True(forgot.IsSuccessStatusCode || forgot.StatusCode == HttpStatusCode.Redirect);
        var link = FakeEmailSender.LinkIn(_factory.Email.Last(teacher.Email!));
        var f = Fragment(link);
        Assert.Equal(teacher.Id, f["uid"]);

        var reset = await PostFormAsync(NewClient(_factory), "/Identity/Account/ResetPassword", new()
        {
            ["Uid"] = f["uid"], ["Token"] = f["token"], ["NewPassword"] = "ResetPass1234", ["ConfirmPassword"] = "ResetPass1234"
        });
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.True(IsSignInRedirect(await signedIn.GetAsync("/Teacher")), "existing session survived a reset");
        await SignInAsync(_factory, teacher.UserName!, "ResetPass1234");

        var reuse = await PostFormAsync(NewClient(_factory), "/Identity/Account/ResetPassword", new()
        {
            ["Uid"] = f["uid"], ["Token"] = f["token"], ["NewPassword"] = "OtherPass1234", ["ConfirmPassword"] = "OtherPass1234"
        });
        Assert.Equal(HttpStatusCode.OK, reuse.StatusCode);
        await SignInAsync(_factory, teacher.UserName!, "ResetPass1234");
    }

    [Fact]
    public async Task Forgot_password_does_not_reveal_whether_an_account_exists()
    {
        var before = _factory.Email.Sent.Count;
        var unknown = await PostFormAsync(NewClient(_factory), "/Identity/Account/ForgotPassword", new() { ["Login"] = "nobody-here@example.test" });
        var teacher = await CreateAsync(_factory, "Exists", Roles.Teacher);
        var known = await PostFormAsync(NewClient(_factory), "/Identity/Account/ForgotPassword", new() { ["Login"] = teacher.Email! });
        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(known.Headers.Location?.OriginalString, unknown.Headers.Location?.OriginalString);
        Assert.Equal(before + 1, _factory.Email.Sent.Count);
    }

    [Fact]
    public async Task Emailed_invitation_body_contains_the_link_but_the_database_does_not()
    {
        var client = await SignInSuperAdminAsync(_factory);
        var email = $"mailed-{Guid.NewGuid():N}@example.test";
        var response = await PostFormAsync(client, "/Admin/Admins/Add", new()
        {
            ["Mode"] = "invite",
            ["Input.DisplayName"] = "Mailed Invitee",
            ["Email"] = email,
            ["SendEmail"] = "true"
        });
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect);
        var message = _factory.Email.Last(email);
        var token = Fragment(FakeEmailSender.LinkIn(message))["token"];
        await using var db = _factory.CreateDbContext();
        var row = await db.AccountInvitations.SingleAsync(i => i.Email == email);
        Assert.True(row.DeliveredByEmail);
        Assert.NotEqual(token, row.TokenHash);
        Assert.Equal(Evalora.Services.Accounts.AccountTokens.Hash(token), row.TokenHash);
    }
}
