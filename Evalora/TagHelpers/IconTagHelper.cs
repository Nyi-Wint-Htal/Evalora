using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Evalora.TagHelpers;

// Renders a Lucide icon from the self-hosted sprite (wwwroot/icons/lucide.svg):
//   <icon name="file-check" />            decorative (aria-hidden)
//   <icon name="x" label="Close" />        meaningful (role="img" + title)
// Icons inherit colour from text (stroke: currentColor in CSS).
[HtmlTargetElement("icon", TagStructure = TagStructure.WithoutEndTag)]
public partial class IconTagHelper : TagHelper
{
    private const string SpritePath = "/icons/lucide.svg";
    private readonly IFileVersionProvider _fileVersionProvider;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public IconTagHelper(IFileVersionProvider fileVersionProvider, IHttpContextAccessor httpContextAccessor)
    {
        _fileVersionProvider = fileVersionProvider;
        _httpContextAccessor = httpContextAccessor;
    }

    public string Name { get; set; } = string.Empty;

    // Accessible name. Leave empty for decorative icons next to visible text.
    public string? Label { get; set; }

    public string? Class { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (!IconName().IsMatch(Name))
            throw new InvalidOperationException($"Invalid icon name '{Name}'.");

        var pathBase = _httpContextAccessor.HttpContext?.Request.PathBase ?? PathString.Empty;
        var href = _fileVersionProvider.AddFileVersionToPath(pathBase, SpritePath) + "#" + Name;

        output.TagName = "svg";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", string.IsNullOrWhiteSpace(Class) ? "ev-icon" : "ev-icon " + Class);
        output.Attributes.SetAttribute("focusable", "false");

        var encoder = HtmlEncoder.Default;
        if (string.IsNullOrWhiteSpace(Label))
        {
            output.Attributes.SetAttribute("aria-hidden", "true");
            output.Content.SetHtmlContent($"<use href=\"{encoder.Encode(href)}\"></use>");
        }
        else
        {
            output.Attributes.SetAttribute("role", "img");
            output.Attributes.SetAttribute("aria-label", Label);
            output.Content.SetHtmlContent(
                $"<title>{encoder.Encode(Label)}</title><use href=\"{encoder.Encode(href)}\"></use>");
        }
    }

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex IconName();
}
