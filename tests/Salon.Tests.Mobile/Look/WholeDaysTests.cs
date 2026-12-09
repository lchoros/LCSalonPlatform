using System.Text.RegularExpressions;
using Salon.Mobile.Core.Look;

namespace Salon.Tests.Mobile.Look;

/// <summary>
/// The row of days never rests on a cut day (ADR 0129): a whole number of day tiles fits the width exactly, with the
/// row's margins and gaps as they were, and the row snaps to whole days.
/// </summary>
public partial class WholeDaysTests
{
    private static readonly string AppFolder = Path.Combine(RepositoryRoot(), "src", "Mobile", "Salon.Mobile");

    [Theory]
    [InlineData(320, 4, 66.0)]
    [InlineData(360, 5, 59.2)]
    [InlineData(390, 5, 65.2)]
    [InlineData(412, 5, 69.6)]
    [InlineData(430, 6, 59.67)]
    [InlineData(768, 11, 59.64)]
    public void At_ordinary_text_a_whole_number_of_days_fills_the_width(double width, int count, double tile)
    {
        var fit = WholeDays.Fit(width, WholeDays.MinimumTile(1));

        fit.Count.ShouldBe(count);
        fit.TileWidth.ShouldBe(tile, 0.01);
        Filled(fit).ShouldBe(width, 0.001, "the days, their gaps and the two margins are the whole width");
        fit.TileWidth.ShouldBeGreaterThanOrEqualTo(WholeDays.Tile, "no tile is narrower than the one the words were made for");
    }

    [Theory]
    [InlineData(320, 3, 90.67)]
    [InlineData(360, 4, 76.0)]
    [InlineData(390, 4, 83.5)]
    [InlineData(412, 4, 89.0)]
    [InlineData(430, 4, 93.5)]
    [InlineData(768, 8, 85.0)]
    public void At_large_text_fewer_and_wider_days_fit(double width, int count, double tile)
    {
        var fit = WholeDays.Fit(width, WholeDays.MinimumTile(1.3));

        fit.Count.ShouldBe(count);
        fit.TileWidth.ShouldBe(tile, 0.01);
        Filled(fit).ShouldBe(width, 0.001);
        fit.TileWidth.ShouldBeGreaterThanOrEqualTo(WholeDays.Tile * 1.3);
    }

    [Theory]
    [InlineData(0.85)]
    [InlineData(1)]
    [InlineData(1.3)]
    [InlineData(2)]
    public void A_tile_is_never_smaller_than_its_words_need_or_a_finger(double textScale)
    {
        WholeDays.MinimumTile(textScale).ShouldBeGreaterThanOrEqualTo(WholeDays.Tile * Math.Max(1, textScale));
        WholeDays.MinimumTile(textScale).ShouldBeGreaterThanOrEqualTo(WholeDays.TouchTarget);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_window_too_narrow_for_one_tile_still_shows_one_day(double width)
    {
        var fit = WholeDays.Fit(width, WholeDays.MinimumTile(1));

        fit.Count.ShouldBe(1);
        fit.TileWidth.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Theory]
    [InlineData(0, 14, 5, 0)]
    [InlineData(1, 14, 5, 0)]
    [InlineData(2, 14, 5, 0)]
    [InlineData(3, 14, 5, 1)]
    [InlineData(7, 14, 5, 5)]
    [InlineData(12, 14, 5, 9)]
    [InlineData(13, 14, 5, 9)]
    [InlineData(5, 14, 4, 4)]
    [InlineData(3, 4, 5, 0)]
    [InlineData(-1, 14, 5, 0)]
    public void The_chosen_day_is_shown_whole_and_as_near_the_middle_as_the_ends_allow(int chosen, int total, int count, int first)
    {
        var shown = WholeDays.FirstShown(chosen, total, count);

        shown.ShouldBe(first);
        if (chosen >= 0 && total > 0)
        {
            chosen.ShouldBeInRange(shown, shown + count - 1, "the chosen day is in sight, not cut");
        }
    }

    /// <summary>The page builds the row as a snapping list sized from this class, not as a free scroll.</summary>
    [Fact]
    public void The_row_of_days_snaps_to_whole_days_and_takes_its_tile_width_from_the_fit()
    {
        var page = File.ReadAllText(Path.Combine(AppFolder, "Screens", "TimePage.xaml"));
        var row = DayRow().Match(page);

        row.Success.ShouldBeTrue("the row of days is a CollectionView named DayRow");
        row.Value.ShouldContain("SnapPointsType=\"Mandatory\"");
        row.Value.ShouldContain("SnapPointsAlignment=\"Start\"");
        row.Value.ShouldContain("ItemSpacing=\"0\"", customMessage: "the gap is in the tiles: Windows widens the list's own spacing");
        row.Value.ShouldContain($"x:Name=\"DayRow\" Margin=\"{WholeDays.RowMargin},0\"");
        row.Value.ShouldContain($"<Grid Padding=\"{WholeDays.Gap / 2},0\">");
        (WholeDays.RowMargin + (WholeDays.Gap / 2)).ShouldBe(WholeDays.Margin, "the first tile's edge is where the margin says");
        row.Value.ShouldContain("WidthRequest=\"{DynamicResource DayTileWidth}\"");
    }

    private static double Filled((int Count, double TileWidth) fit)
    {
        return (2 * WholeDays.Margin) + (fit.Count * fit.TileWidth) + ((fit.Count - 1) * WholeDays.Gap);
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Salon.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("Salon.slnx not found above the test's folder.");
    }

    [GeneratedRegex("""<CollectionView\s+x:Name="DayRow".*?</CollectionView>""", RegexOptions.Singleline)]
    private static partial Regex DayRow();
}