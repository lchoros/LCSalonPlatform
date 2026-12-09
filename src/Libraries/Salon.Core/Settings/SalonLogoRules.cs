using Salon.Core.Pictures;

namespace Salon.Core.Settings;

/// <summary>
/// Where the salon's logo stands at the top of its pages (ADR 0132): in a box as tall as the header's line allows and as
/// wide as the logo's shape asks, never wider than the most the header can spare, so a very wide logo cannot push the
/// menu away. The file itself follows <see cref="PictureRules"/>, like every picture a salon uploads.
/// </summary>
public static class SalonLogoRules
{
    /// <summary>The height of the logo in the header, in CSS pixels: inside the 44-pixel line the name stands on.</summary>
    public const int ShownHeight = 40;

    /// <summary>The widest the header shows a logo, in CSS pixels (a phone's stylesheet narrows it further).</summary>
    public const int MaxShownWidth = 240;

    /// <summary>The height the owner is asked for: twice what is shown, so it is sharp on a phone's screen.</summary>
    public const int RecommendedMinHeight = 2 * ShownHeight;

    /// <summary>
    /// The box the logo is shown in: <see cref="ShownHeight"/> tall and as wide as its shape, unless that is wider than
    /// <see cref="MaxShownWidth"/>, when it is that wide and less tall. Never less than a pixel either way.
    /// </summary>
    public static PictureSize Box(PictureSize picture)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(picture.Width, nameof(picture));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(picture.Height, nameof(picture));

        var width = Math.Max(1, (int)Math.Round((double)picture.Width * ShownHeight / picture.Height, MidpointRounding.AwayFromZero));
        if (width <= MaxShownWidth)
        {
            return new PictureSize(width, ShownHeight);
        }

        var height = Math.Max(1, (int)Math.Round((double)picture.Height * MaxShownWidth / picture.Width, MidpointRounding.AwayFromZero));
        return new PictureSize(MaxShownWidth, height);
    }
}