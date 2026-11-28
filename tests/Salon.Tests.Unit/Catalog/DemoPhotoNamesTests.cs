using Salon.Services.Seeding;

namespace Salon.Tests.Unit.Catalog;

/// <summary>
/// The names the demo seed looks for its pictures under (ADR 0100): <c>staff-{slug}.jpg</c> and
/// <c>service-{slug}.jpg</c>, the slug lower-case letters and digits joined by single hyphens. The exact names of the
/// six people and of a few services are pinned here, because the README sends whoever adds a picture to this list.
/// </summary>
public class DemoPhotoNamesTests
{
    [Theory]
    [InlineData("Anna Kowalska", "anna-kowalska")]
    [InlineData("HAIR MEN 17: Haircut Scissors", "hair-men-17-haircut-scissors")]
    [InlineData("  Cut & blow-dry  ", "cut-blow-dry")]
    [InlineData("HAIR KIDS 21: Boy's Haircut · Option 1", "hair-kids-21-boys-haircut-option-1")]
    [InlineData("BROWS02: Eyebrows Regulation (Wax or Twizzers)", "brows02-eyebrows-regulation-wax-or-twizzers")]
    [InlineData("Zoë Brontë", "zoe-bronte")]
    [InlineData("Łucja Żółć", "lucja-zolc")]
    [InlineData("---", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void A_slug_is_lower_case_letters_and_digits_joined_by_single_hyphens(string? name, string expected)
    {
        DemoPhotoNames.Slug(name).ShouldBe(expected);
    }

    [Fact]
    public void The_six_demo_people_are_looked_for_under_these_names()
    {
        string[] team = ["Anna Kowalska", "Tom Reed", "Priya Shah", "Ella Morgan", "Marek Nowicki", "Grace Okafor"];

        team.Select(DemoPhotoNames.ForStaff).ShouldBe(
        [
            "staff-anna-kowalska.jpg",
            "staff-tom-reed.jpg",
            "staff-priya-shah.jpg",
            "staff-ella-morgan.jpg",
            "staff-marek-nowicki.jpg",
            "staff-grace-okafor.jpg",
        ]);
    }

    [Fact]
    public void A_service_is_looked_for_under_its_name_and_options_also_under_the_title_they_share()
    {
        DemoPhotoNames.ForService("BROWS04: Brows Lamination").ShouldBe("service-brows04-brows-lamination.jpg");
        DemoPhotoNames.ForService("EYELASHES02: Lash Lift & Botox").ShouldBe("service-eyelashes02-lash-lift-botox.jpg");
        DemoPhotoNames.ForService("HAIR WOMEN 14: Keratin").ShouldBe("service-hair-women-14-keratin.jpg");
    }

    [Fact]
    public void A_name_with_no_embedded_picture_finds_nothing()
    {
        var source = new EmbeddedDemoPhotoSource();

        source.Find("staff-nobody-of-that-name.jpg").ShouldBeNull();
        source.Find(string.Empty).ShouldBeNull();
    }
}