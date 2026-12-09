namespace Salon.Mobile.Core.Look;

/// <summary>
/// The row of days on the time screen never rests on a cut day (ADR 0129): from the width of the screen, how many whole
/// day tiles fit with the row's margins and gaps, and how wide each is so that they fill it exactly. Pure.
/// </summary>
public static class WholeDays
{
    /// <summary>The row's margin at each side, as the rest of the screen has.</summary>
    public const double Margin = 16;

    /// <summary>The gap between two days.</summary>
    public const double Gap = 8;

    /// <summary>
    /// The list's own margin: each tile carries half a gap at each side, so the first tile's edge is at <see cref="Margin"/>.
    /// </summary>
    public const double RowMargin = Margin - (Gap / 2);

    /// <summary>The narrowest tile the weekday and the day's number fit in at the phone's ordinary text size.</summary>
    public const double Tile = 58;

    /// <summary>The smallest thing a finger can tap reliably.</summary>
    public const double TouchTarget = 44;

    /// <summary>
    /// The narrowest a tile may be at the phone's text size (<paramref name="textScale"/>, 1 for ordinary): the words grow
    /// with the text, a smaller text size never shrinks the tile below its ordinary width, and never below a finger.
    /// </summary>
    public static double MinimumTile(double textScale)
    {
        return Math.Max(TouchTarget, Tile * Math.Max(1, textScale));
    }

    /// <summary>
    /// How many whole days fit in <paramref name="width"/> (the screen's) with tiles no narrower than
    /// <paramref name="minimumTile"/>, and the width that makes them fill it: at least one day, however narrow.
    /// </summary>
    public static (int Count, double TileWidth) Fit(double width, double minimumTile)
    {
        var room = width - (2 * Margin);
        var count = minimumTile > 0 ? (int)Math.Floor((room + Gap) / (minimumTile + Gap)) : 1;
        count = Math.Max(1, count);
        return (count, Math.Max(0, (room - ((count - 1) * Gap)) / count));
    }

    /// <summary>
    /// The first day to show when <paramref name="count"/> fit and the chosen one is at <paramref name="chosen"/> of
    /// <paramref name="total"/>: the chosen day whole and as near the middle as the two ends of the row allow.
    /// </summary>
    public static int FirstShown(int chosen, int total, int count)
    {
        if (chosen < 0 || count < 1 || total <= count)
        {
            return 0;
        }

        return Math.Clamp(chosen - ((count - 1) / 2), 0, total - count);
    }
}