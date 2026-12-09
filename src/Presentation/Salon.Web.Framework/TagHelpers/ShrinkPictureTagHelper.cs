using System.Globalization;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Salon.Core.Pictures;
using Salon.Services.Localization;

namespace Salon.Web.Framework.TagHelpers;

/// <summary>
/// <c>&lt;input type="file" shrink-picture="Face" shrink-status="…" /&gt;</c> opts a picture input in to being made
/// smaller by the browser before it is sent (ADR 0121, <c>wwwroot/js/shrink-picture.js</c>). It writes what the script
/// needs as data attributes: the cap and the longest side from <see cref="PictureRules"/>, the id of the line that says
/// what happened, and the words of that line, so the script holds no number of its own and no text. Without script the
/// attributes do nothing and the server judges the file as it always has.
/// </summary>
[HtmlTargetElement("input", Attributes = "shrink-picture")]
public sealed class ShrinkPictureTagHelper(ILocalizationService localizer) : TagHelper
{
    /// <summary>What the picture is for; it sets the longest side (<see cref="PictureRules.LongestSide"/>).</summary>
    public PictureUse ShrinkPicture { get; set; }

    /// <summary>The id of the line under the input (a <c>role="status"</c> element) that says the photo was made smaller.</summary>
    public string? ShrinkStatus { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Attributes.SetAttribute("data-shrink-picture", ShrinkPicture switch
        {
            PictureUse.Face => "face",
            PictureUse.Service => "service",
            PictureUse.Logo => "logo",
            _ => "gallery",
        });
        output.Attributes.SetAttribute("data-shrink-max-bytes", PictureRules.MaxBytes.ToString(CultureInfo.InvariantCulture));
        output.Attributes.SetAttribute("data-shrink-side", PictureRules.LongestSide(ShrinkPicture).ToString(CultureInfo.InvariantCulture));
        if (ShrinkPicture == PictureUse.Logo)
        {
            // A logo keeps its see-through parts (ADR 0132): the script makes a PNG (or a WebP) of it instead of a JPEG on white.
            output.Attributes.SetAttribute("data-shrink-keep-clear", "true");
        }

        if (!string.IsNullOrEmpty(ShrinkStatus))
        {
            output.Attributes.SetAttribute("data-shrink-status", ShrinkStatus);
        }

        output.Attributes.SetAttribute("data-shrink-working", localizer["Common.Picture.Shrinking"]);
        output.Attributes.SetAttribute("data-shrink-said", localizer["Common.Picture.Shrunk"]);
        output.Attributes.SetAttribute("data-shrink-kb", localizer["Common.Picture.Kilobytes"]);
        output.Attributes.SetAttribute("data-shrink-mb", localizer["Common.Picture.Megabytes"]);
    }
}