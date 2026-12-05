using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Evalora.Ui;

/// <summary>
/// Remembers a list page's filters for the browser session, so opening an item
/// and coming back (Back link, sidebar, after saving) shows the same filtered list.
/// <para>
/// Links and forms on the list always send <see cref="Marker"/>, so a URL with any
/// query string is an explicit choice (including "no filters") and is remembered;
/// a bare URL brings the remembered filters back.
/// </para>
/// </summary>
public static partial class FilterMemory
{
    /// <summary>Query key sent by the list's own filter links and forms.</summary>
    public const string Marker = "f";

    /// <summary>
    /// Returns the URL to redirect to when a bare list URL has remembered filters;
    /// otherwise remembers the current filters and returns null.
    /// </summary>
    public static string? Restore(HttpContext http, string cookieName)
    {
        var request = http.Request;
        if (!HttpMethods.IsGet(request.Method)) return null;

        if (!request.QueryString.HasValue)
        {
            var saved = request.Cookies[cookieName];
            return saved != null && SafeQuery().IsMatch(saved) ? request.PathBase + request.Path + saved : null;
        }

        var query = request.QueryString.Value!;
        if (query.Length <= 1000 && SafeQuery().IsMatch(query) && !request.Query.ContainsKey("handler"))
        {
            http.Response.Cookies.Append(cookieName, query, new CookieOptions
            {
                Path = (request.PathBase + request.Path).ToString(),
                HttpOnly = true,
                Secure = request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true
            });
        }
        return null;
    }

    // A query string of encoded key=value pairs only (no line breaks or other surprises).
    [GeneratedRegex(@"^\?[A-Za-z0-9_\-.~%+=&]*$")]
    private static partial Regex SafeQuery();
}
