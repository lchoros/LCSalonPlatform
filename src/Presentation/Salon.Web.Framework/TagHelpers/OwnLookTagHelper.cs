using Microsoft.AspNetCore.Razor.TagHelpers;
using Salon.Core.Identity;
using Salon.Web.Framework.Identity;

namespace Salon.Web.Framework.TagHelpers;

/// <summary>
/// <c>&lt;html own-look="@adminShell"&gt;</c> writes the signed-in person's own look (ADR 0128) on the page's first
/// byte, so no script decides it and nothing flashes: <c>data-theme="dark"</c> or <c>data-theme="device"</c>. Only
/// where the layout says the page is the back office; the salon's public pages never carry it. The light look writes
/// nothing at all, so its markup is exactly what it was before the choice existed (Razor would write an empty
/// <c>data-*</c> attribute for a null value, which is why this is a tag helper and not an attribute in the layout).
/// </summary>
[HtmlTargetElement("html", Attributes = AttributeName)]
public sealed class OwnLookTagHelper(ICurrentLook currentLook) : TagHelper
{
    private const string AttributeName = "own-look";

    /// <summary>True on a page of the back office, where the person's own look applies.</summary>
    [HtmlAttributeName(AttributeName)]
    public bool OwnLook { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!OwnLook)
        {
            return;
        }

        if (Looks.ThemeAttribute(await currentLook.GetAsync().ConfigureAwait(false)) is { } theme)
        {
            output.Attributes.SetAttribute("data-theme", theme);
        }
    }
}