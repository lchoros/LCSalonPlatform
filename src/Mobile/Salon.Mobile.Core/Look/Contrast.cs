using System.Globalization;

namespace Salon.Mobile.Core.Look;

/// <summary>The WCAG 2 contrast ratio of two "#RRGGBB" colours (1 to 21), so each palette's pairs can be checked. Pure.</summary>
public static class Contrast
{
    /// <summary>What WCAG AA asks of words up to 18 (or 14 bold): the app's buttons, chips and labels all are.</summary>
    public const double AaText = 4.5;

    /// <summary>What WCAG AA asks of the edges and marks of controls (non-text contrast).</summary>
    public const double AaMarks = 3.0;

    public static double Ratio(string first, string second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Relative luminance, WCAG 2's formula on sRGB.</summary>
    public static double Luminance(string hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hex);
        var value = hex.TrimStart('#');
        if (value.Length != 6 || !int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            throw new FormatException($"Not a #RRGGBB colour: {hex}");
        }

        return (0.2126 * Channel(rgb >> 16)) + (0.7152 * Channel(rgb >> 8)) + (0.0722 * Channel(rgb));
    }

    private static double Channel(int value)
    {
        var c = (value & 0xFF) / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}