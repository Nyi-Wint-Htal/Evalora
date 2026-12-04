using System.Net;
using System.Text.RegularExpressions;
using Evalora.Models;

namespace Evalora.Tests;

// Question bank filters: subject, level, format, status, sort, facet counts,
// pagination and the "remove filter" chips. Synthetic content only.
public class QuestionBankFilterTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public QuestionBankFilterTests(EvaloraFactory factory) => _factory = factory;

    private sealed record Bank(string Token, int SubjectA, int SubjectB, int Level1, int Level2);

    // Token-tagged questions so each test sees only its own rows (via Search):
    //   A/L1 MultipleChoice active ×2, A/L2 TrueFalse active, A/L1 TrueFalse inactive,
    //   B/L1 MultipleChoice active, B/L2 MultipleChoice active.
    private async Task<Bank> SeedAsync()
    {
        var token = "qbf" + Guid.NewGuid().ToString("N")[..8];
        await using var db = _factory.CreateDbContext();
        var a = new Subject { Name = $"Subject A {token}" };
        var b = new Subject { Name = $"Subject B {token}" };
        var l1 = new Level { Name = $"Level 1 {token}" };
        var l2 = new Level { Name = $"Level 2 {token}" };
        db.AddRange(a, b, l1, l2);
        await db.SaveChangesAsync();

        Question Q(string text, Subject s, Level l, string type, bool active = true) => new()
        {
            Text = $"{token} {text}", Subject = s, Level = l, QuestionType = type, IsActive = active
        };
        db.Questions.AddRange(
            Q("delta A1 mc", a, l1, "MultipleChoice"),
            Q("bravo A1 mc", a, l1, "MultipleChoice"),
            Q("charlie A2 tf", a, l2, "TrueFalse"),
            Q("alpha A1 tf off", a, l1, "TrueFalse", active: false),
            Q("echo B1 mc", b, l1, "MultipleChoice"),
            Q("foxtrot B2 mc", b, l2, "MultipleChoice"));
        await db.SaveChangesAsync();
        return new Bank(token, a.Id, b.Id, l1.Id, l2.Id);
    }

    private async Task<string> GetAsync(string query)
    {
        var client = await TestStaff.SignInSuperAdminAsync(_factory);
        var response = await client.GetAsync("/Admin/Questions?" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<string> RowTexts(string html) =>
        Regex.Matches(html, "class=\"ev-qcard-text\"><a [^>]*>([^<]*)</a>")
            .Select(m => m.Groups[1].Value.Trim()).ToList();

    // href of the first <a> whose attributes contain the marker, whatever their order.
    private static string Href(string html, string marker)
    {
        var tag = Regex.Matches(html, "<a\\s[^>]*>").Select(m => m.Value).First(t => t.Contains(marker));
        return Regex.Match(tag, "href=\"([^\"]*)\"").Groups[1].Value;
    }

    private static string OptionText(string html, string selectId, int value)
    {
        var select = Regex.Match(html, $"<select[^>]*id=\"{selectId}\"[\\s\\S]*?</select>").Value;
        return Regex.Match(select, $"<option value=\"{value}\"[^>]*>([^<]*)</option>").Groups[1].Value;
    }

    [Fact]
    public async Task Subject_and_level_filters_narrow_the_list()
    {
        var bank = await SeedAsync();

        var html = await GetAsync($"Search={bank.Token}&SubjectId={bank.SubjectA}&LevelId={bank.Level1}");
        var rows = RowTexts(html);

        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Contains(" A1 ", r));
        Assert.Contains("Remove subject filter: Subject A " + bank.Token, html);
        Assert.Contains("Remove level filter: Level 1 " + bank.Token, html);
    }

    [Fact]
    public async Task Filters_combine_with_format_and_status()
    {
        var bank = await SeedAsync();

        var rows = RowTexts(await GetAsync($"Search={bank.Token}&SubjectId={bank.SubjectA}&TypeFilter=TrueFalse&StatusFilter=Active"));

        Assert.Equal([$"{bank.Token} charlie A2 tf"], rows);
    }

    [Fact]
    public async Task Each_option_counts_what_it_would_show_given_the_other_filters()
    {
        var bank = await SeedAsync();

        var html = await GetAsync($"Search={bank.Token}&SubjectId={bank.SubjectA}");

        // Levels are counted within subject A.
        Assert.EndsWith("(3)", OptionText(html, "LevelId", bank.Level1));
        Assert.EndsWith("(1)", OptionText(html, "LevelId", bank.Level2));
        // Subjects ignore the subject filter itself, so B still shows its 2.
        Assert.EndsWith("(4)", OptionText(html, "SubjectId", bank.SubjectA));
        Assert.EndsWith("(2)", OptionText(html, "SubjectId", bank.SubjectB));
    }

    [Fact]
    public async Task Unknown_values_are_ignored_rather_than_failing()
    {
        var bank = await SeedAsync();

        var html = await GetAsync($"Search={bank.Token}&SubjectId=987654&LevelId=-1&TypeFilter=Essay&StatusFilter=Deleted&Sort=random&p=999");

        Assert.Equal(6, RowTexts(html).Count);
        Assert.DoesNotContain("Remove subject filter", html);
        Assert.DoesNotContain("Remove level filter", html);
        Assert.DoesNotContain("Remove format filter", html);
        Assert.DoesNotContain("Remove status filter", html);
    }

    [Fact]
    public async Task Sorts_by_text_and_by_age()
    {
        var bank = await SeedAsync();

        var byText = RowTexts(await GetAsync($"Search={bank.Token}&Sort=text"));
        Assert.Equal(byText.OrderBy(t => t, StringComparer.Ordinal).ToList(), byText);
        Assert.StartsWith($"{bank.Token} alpha", byText[0]);

        // Rows were saved in one batch, so ties on UpdatedAt fall back to Id.
        var oldest = RowTexts(await GetAsync($"Search={bank.Token}&Sort=oldest"));
        var newest = RowTexts(await GetAsync($"Search={bank.Token}"));
        Assert.Equal(oldest.AsEnumerable().Reverse(), newest);
    }

    [Fact]
    public async Task Removing_one_chip_keeps_the_other_filters()
    {
        var bank = await SeedAsync();

        var html = await GetAsync($"Search={bank.Token}&SubjectId={bank.SubjectA}&LevelId={bank.Level1}&Sort=text");
        var href = Href(html, "aria-label=\"Remove level filter");

        Assert.Contains($"SubjectId={bank.SubjectA}", href);
        Assert.Contains($"Search={bank.Token}", href);
        Assert.Contains("Sort=text", href);
        Assert.DoesNotContain("LevelId", href);
    }

    [Fact]
    public async Task Pagination_links_keep_the_filters()
    {
        var token = "qbp" + Guid.NewGuid().ToString("N")[..8];
        int subjectId;
        await using (var db = _factory.CreateDbContext())
        {
            var subject = new Subject { Name = $"Paged {token}" };
            var level = new Level { Name = $"Paged {token}" };
            db.AddRange(subject, level);
            for (var i = 0; i < 30; i++)
                db.Questions.Add(new Question { Text = $"{token} q{i:00}", Subject = subject, Level = level, QuestionType = "TrueFalse" });
            await db.SaveChangesAsync();
            subjectId = subject.Id;
        }

        var first = await GetAsync($"Search={token}&SubjectId={subjectId}");
        Assert.Equal(25, RowTexts(first).Count);
        var next = Href(first, "aria-label=\"Next page\"");
        Assert.Contains($"SubjectId={subjectId}", next);
        Assert.Contains($"Search={token}", next);
        Assert.Contains("p=2", next);

        var second = await GetAsync($"Search={token}&SubjectId={subjectId}&p=2");
        Assert.Equal(5, RowTexts(second).Count);
    }

    [Fact]
    public async Task Teachers_cannot_open_the_question_bank()
    {
        var teacher = await TestStaff.CreateAsync(_factory, "Filter Teacher", "Teacher");
        var client = await TestStaff.SignInAsync(_factory, teacher.UserName!);

        var response = await client.GetAsync("/Admin/Questions?SubjectId=1");

        Assert.True(TestStaff.IsAccessDenied(response));
    }
}
