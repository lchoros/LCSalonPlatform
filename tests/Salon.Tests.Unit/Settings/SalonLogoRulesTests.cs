using Salon.Core.Pictures;
using Salon.Core.Settings;

namespace Salon.Tests.Unit.Settings;

/// <summary>
/// The box a salon's logo is shown in at the top of its pages (ADR 0132): as tall as the header allows, as wide as its
/// shape asks, and never wider than the most the header can give it, so a very wide logo cannot push the menu away.
/// </summary>
public class SalonLogoRulesTests
{
    [Theory]
    [InlineData(400, 100, 160, 40)]
    [InlineData(800, 200, 160, 40)]
    [InlineData(300, 600, 20, 40)]
    [InlineData(1200, 120, 240, 24)]
    [InlineData(1, 1, 40, 40)]
    [InlineData(10000, 1, 240, 1)]
    [InlineData(960, 160, 240, 40)]
    public void The_box_keeps_the_shape_within_the_height_and_the_widest(int width, int height, int boxWidth, int boxHeight)
    {
        var box = SalonLogoRules.Box(new PictureSize(width, height));

        box.ShouldBe(new PictureSize(boxWidth, boxHeight));
        box.Height.ShouldBeLessThanOrEqualTo(SalonLogoRules.ShownHeight);
        box.Width.ShouldBeLessThanOrEqualTo(SalonLogoRules.MaxShownWidth);
    }

    [Fact]
    public void The_numbers_the_hint_gives_follow_from_the_box()
    {
        SalonLogoRules.ShownHeight.ShouldBe(40);
        SalonLogoRules.RecommendedMinHeight.ShouldBe(2 * SalonLogoRules.ShownHeight, "sharp on a phone's screen, which has two or three pixels to a point");
        PictureRules.LongestSide(PictureUse.Logo).ShouldBe(PictureRules.LogoLongestSide);
        PictureRules.LogoLongestSide.ShouldBeGreaterThanOrEqualTo(2 * SalonLogoRules.MaxShownWidth, "a logo made smaller is still sharp at its widest");
    }

    [Fact]
    public void A_size_of_nothing_has_no_box()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => SalonLogoRules.Box(new PictureSize(0, 10)));
        Should.Throw<ArgumentOutOfRangeException>(() => SalonLogoRules.Box(new PictureSize(10, -1)));
    }
}