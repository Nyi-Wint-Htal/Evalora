using System.Net;

namespace Evalora.Tests;

/// <summary>List filters are remembered when an admin opens an item and comes back.</summary>
public class FilterMemoryTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public FilterMemoryTests(EvaloraFactory factory) => _factory = factory;

    [Theory]
    [InlineData("/Admin/Questions", "?f=1&LevelId=1&TypeFilter=TrueFalse")]
    [InlineData("/Admin/Passages", "?f=1&q=river&LevelId=1")]
    public async Task Filters_come_back_on_a_bare_list_url_until_cleared(string list, string filters)
    {
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);

        // No filters remembered yet: the bare list just shows.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(list)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(list + filters)).StatusCode);
        var back = await admin.GetAsync(list);
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.Equal(list + filters, back.Headers.Location!.OriginalString);

        // Clearing is remembered too.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(list + "?f=1")).StatusCode);
        Assert.Equal(list + "?f=1", (await admin.GetAsync(list)).Headers.Location!.OriginalString);

        // A different admin (another browser) starts unfiltered.
        var other = await TestStaff.SignInSuperAdminAsync(_factory);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(list)).StatusCode);
    }

    [Fact]
    public async Task Filter_links_on_the_question_bank_keep_the_marker()
    {
        var admin = await TestStaff.SignInSuperAdminAsync(_factory);
        var html = WebUtility.HtmlDecode(await admin.GetStringAsync("/Admin/Questions?f=1&StatusFilter=Active"));
        Assert.Contains("name=\"f\" value=\"1\"", html);
        Assert.Contains("/Admin/Questions?f=1", html); // remove-filter chip and Clear filters
    }
}
