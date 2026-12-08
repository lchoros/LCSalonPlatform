using Salon.Core.Settings;
using Salon.Services.Settings;

namespace Salon.Tests.Unit.Settings;

/// <summary>What the salon writes about itself for its "About us" page (ADR 0108): the intro, the facilities and one link.</summary>
public class AboutRulesTests
{
    [Theory]
    [InlineData("https://www.facebook.com/studio20")]
    [InlineData("https://instagram.com/studio20?igsh=abc")]
    [InlineData("  https://www.facebook.com/studio20  ")]
    public void A_social_link_is_a_whole_https_address(string link)
    {
        AboutRules.IsSocialLink(link).ShouldBeTrue(link);
    }

    [Theory]
    [InlineData("http://www.facebook.com/studio20")]
    [InlineData("facebook.com/studio20")]
    [InlineData("www.facebook.com/studio20")]
    [InlineData("https://")]
    [InlineData("https://localhost/studio20")]
    [InlineData("https://user:secret@www.facebook.com/studio20")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hello")]
    [InlineData("https://www.facebook.com/studio 20")]
    public void Anything_else_is_not_a_social_link(string link)
    {
        AboutRules.IsSocialLink(link).ShouldBeFalse(link);
    }

    [Fact]
    public void A_social_link_has_a_length_limit()
    {
        var link = "https://www.facebook.com/" + new string('a', AboutRules.SocialLinkMaxLength);

        AboutRules.IsSocialLink(link).ShouldBeFalse();
    }

    [Theory]
    [InlineData("https://www.facebook.com/studio20/", "facebook.com/studio20")]
    [InlineData("https://instagram.com/studio20?igsh=abc", "instagram.com/studio20")]
    [InlineData("https://www.studio20.example", "studio20.example")]
    [InlineData("https://www.facebook.com/studio20#about", "facebook.com/studio20")]
    public void A_link_is_shown_as_its_site_and_page(string link, string shown)
    {
        AboutRules.LinkText(link).ShouldBe(shown);
    }

    [Theory]
    [InlineData("<b>Welcome</b>", true)]
    [InlineData("Hello <script>alert(1)</script>", true)]
    [InlineData("A line</p>", true)]
    [InlineData("<!-- note -->", true)]
    [InlineData("Cuts from < £20 and colour <3", false)]
    [InlineData("We love 2 > 1", false)]
    public void Tags_are_not_plain_text(string intro, bool hasTags)
    {
        AboutRules.HasTags(intro).ShouldBe(hasTags);
    }

    [Fact]
    public void An_intro_is_trimmed_with_one_kind_of_line_break_and_blank_is_nothing()
    {
        AboutRules.NormalizeIntro("  First line\r\nSecond line \r\n").ShouldBe("First line\nSecond line");
        AboutRules.NormalizeIntro(" \r\n ").ShouldBeNull();
        AboutRules.NormalizeIntro(null).ShouldBeNull();
    }

    [Fact]
    public void A_line_break_counts_as_one_character_as_the_browser_counts_it()
    {
        var text = new string('a', AboutRules.IntroMaxLength - 1) + "\r\nb";

        AboutRules.NormalizeIntro(text)!.Length.ShouldBe(AboutRules.IntroMaxLength + 1);
        AboutRules.NormalizeIntro(new string('a', AboutRules.IntroMaxLength - 2) + "\r\nb")!.Length.ShouldBe(AboutRules.IntroMaxLength);
    }

    [Fact]
    public void Ticked_facilities_come_out_one_by_one_in_the_list_s_order()
    {
        AboutRules.Ticked(Amenities.WiFi | Amenities.Parking).ShouldBe([Amenities.Parking, Amenities.WiFi]);
        AboutRules.Ticked(Amenities.None).ShouldBeEmpty();
        AboutRules.All.ShouldBe([Amenities.Parking, Amenities.CardPayments, Amenities.ChildFriendly, Amenities.WiFi, Amenities.StepFreeAccess]);
    }

    [Fact]
    public void The_settings_survive_the_settings_table()
    {
        var settings = new AboutSettings { Intro = "Hello\nthere", Amenities = Amenities.Parking | Amenities.StepFreeAccess, SocialLink = "https://www.facebook.com/studio20" };

        var rows = SettingsBinder.Flatten(settings).ToDictionary(row => row.Key, row => row.Value);
        var back = SettingsBinder.Bind<AboutSettings>(rows);

        back.Intro.ShouldBe("Hello\nthere");
        back.Amenities.ShouldBe(Amenities.Parking | Amenities.StepFreeAccess);
        back.SocialLink.ShouldBe("https://www.facebook.com/studio20");
        SettingsBinder.Bind<AboutSettings>(SettingsBinder.Flatten(new AboutSettings()).ToDictionary(row => row.Key, row => row.Value)).Amenities.ShouldBe(Amenities.None);
    }
}