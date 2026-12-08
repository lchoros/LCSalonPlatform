using Salon.Core.Staff;

namespace Salon.Tests.Unit.Staff;

/// <summary>What the team page says about a person (ADR 0109): the role line, the bio and the first name on the button.</summary>
public class StaffProfileRulesTests
{
    [Theory]
    [InlineData("Anna Kowalska", "Anna")]
    [InlineData("  Tom   Reed ", "Tom")]
    [InlineData("Priya", "Priya")]
    [InlineData("Mary-Jane O'Neill", "Mary-Jane")]
    public void The_button_says_the_first_name(string name, string first)
    {
        StaffProfileRules.FirstName(name).ShouldBe(first);
    }

    [Fact]
    public void A_role_line_is_trimmed_and_blank_is_nothing()
    {
        StaffProfileRules.NormalizeTitle("  Senior stylist ").ShouldBe("Senior stylist");
        StaffProfileRules.NormalizeTitle("   ").ShouldBeNull();
        StaffProfileRules.NormalizeTitle(null).ShouldBeNull();
    }

    [Fact]
    public void A_role_line_has_a_limit()
    {
        StaffProfileRules.TitleFits(new string('a', StaffMember.TitleMaxLength)).ShouldBeTrue();
        StaffProfileRules.TitleFits("  " + new string('a', StaffMember.TitleMaxLength) + "  ").ShouldBeTrue("spaces round it are not kept");
        StaffProfileRules.TitleFits(new string('a', StaffMember.TitleMaxLength + 1)).ShouldBeFalse();
        StaffProfileRules.TitleFits(null).ShouldBeTrue();
    }

    [Fact]
    public void A_bio_keeps_its_lines_and_counts_a_line_break_as_one_character()
    {
        StaffProfileRules.NormalizeBio("  Colour specialist.\r\nTen years in Rochdale. \r\n").ShouldBe("Colour specialist.\nTen years in Rochdale.");
        StaffProfileRules.NormalizeBio(" \r\n ").ShouldBeNull();
        StaffProfileRules.BioFits(new string('a', StaffMember.BioMaxLength - 2) + "\r\nb").ShouldBeTrue();
        StaffProfileRules.BioFits(new string('a', StaffMember.BioMaxLength - 1) + "\r\nb").ShouldBeFalse();
    }

    [Theory]
    [InlineData("<b>Hello</b>", true)]
    [InlineData("Cuts from < £20", false)]
    public void Tags_are_not_plain_text(string text, bool hasTags)
    {
        StaffProfileRules.HasTags(text).ShouldBe(hasTags);
    }
}