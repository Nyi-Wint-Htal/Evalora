using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Evalora.Tests;

// Friendly status pages for page navigations; plain status codes elsewhere.
public class StatusPageTests : IClassFixture<EvaloraFactory>
{
    private readonly EvaloraFactory _factory;

    public StatusPageTests(EvaloraFactory factory) => _factory = factory;

    private HttpClient NewClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost")
    });

    [Fact]
    public async Task Unknown_page_shows_friendly_404_and_keeps_status()
    {
        var client = NewClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/no/such/page");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("wrong turn", html);
        Assert.Contains("Error 404", html);
    }

    [Fact]
    public async Task Non_html_requests_keep_an_empty_404()
    {
        var client = NewClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/no/such/page");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Status_page_is_not_reachable_directly()
    {
        var client = NewClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/status?code=200");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
