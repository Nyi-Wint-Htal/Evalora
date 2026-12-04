using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Evalora.Pages;

/// <summary>
/// Friendly page for empty 4xx/5xx responses to page navigations. Program.cs
/// re-executes GET requests that accept HTML here; the original status code
/// is kept on the response. Requests made directly to this URL get a 404.
/// </summary>
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public class StatusCodeModel : PageModel
{
    public int Code { get; private set; } = StatusCodes.Status404NotFound;

    public IActionResult OnGet(int code)
    {
        if (HttpContext.Features.Get<IStatusCodeReExecuteFeature>() is null)
            return NotFound();

        Code = code is >= 400 and <= 599 ? code : StatusCodes.Status404NotFound;
        return Page();
    }
}
