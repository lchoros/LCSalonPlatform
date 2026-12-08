using Salon.Core.Settings;

namespace Salon.Tests.Unit.Settings;

/// <summary>The colours a salon may give its buttons (ADR 0105).</summary>
public class ButtonColoursTests
{
    [Fact]
    public void A_salon_that_chose_nothing_has_the_purple()
    {
        new LookSettings().ButtonColour.ShouldBe("purple");
        ButtonColours.Default.ShouldBe("purple");
    }

    [Theory]
    [InlineData("sage", "sage")]
    [InlineData("charcoal", "charcoal")]
    [InlineData("purple", "purple")]
    [InlineData("neon", "purple")]
    [InlineData("SAGE", "purple")]
    [InlineData("", "purple")]
    [InlineData(null, "purple")]
    public void A_colour_not_on_offer_shows_as_the_purple(string? saved, string expected)
    {
        ButtonColours.Normalize(saved).ShouldBe(expected);
    }

    [Fact]
    public void The_purple_comes_first_and_every_colour_is_offered_once()
    {
        ButtonColours.All[0].ShouldBe(ButtonColours.Default);
        ButtonColours.All.Distinct().Count().ShouldBe(ButtonColours.All.Count);
        ButtonColours.All.ShouldAllBe(c => ButtonColours.IsOffered(c));
    }
}