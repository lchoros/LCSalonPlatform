using Salon.Core.Catalog;

namespace Salon.Tests.Unit.Catalog;

/// <summary>A category in a price list file (ADR 0101): "Hair" or "Hair &gt; Women", read and written the same way.</summary>
public class CategoryPathTests
{
    [Theory]
    [InlineData("Hair", "Hair", null)]
    [InlineData("  Hair  ", "Hair", null)]
    [InlineData("Hair > Women", "Hair", "Women")]
    [InlineData("Hair>Women", "Hair", "Women")]
    [InlineData("  Hair   >   Women ", "Hair", "Women")]
    [InlineData("Hair >", "Hair", null)]
    [InlineData("> Women", "Women", null)]
    [InlineData("Hair > Women > Long", "Hair", "Women > Long")]
    public void A_heading_is_a_parent_and_perhaps_a_subcategory(string text, string parent, string? subcategory)
    {
        CategoryPath.Parse(text).ShouldBe((parent, subcategory));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" > ")]
    public void A_blank_heading_names_no_category(string? text)
    {
        CategoryPath.Parse(text).ShouldBeNull();
    }

    [Fact]
    public void The_export_writes_what_the_import_reads()
    {
        CategoryPath.Format("Hair", "Women").ShouldBe("Hair > Women");
        CategoryPath.Format("Hair", null).ShouldBe("Hair");
        CategoryPath.Parse(CategoryPath.Format("Hair", "Women")).ShouldBe(("Hair", "Women"));
    }

    [Fact]
    public void Each_name_must_fit_a_category_not_the_whole_line()
    {
        var hundred = new string('a', ServiceRules.CategoryNameMaxLength);

        CategoryPath.Fits(null).ShouldBeTrue();
        CategoryPath.Fits(hundred).ShouldBeTrue();
        CategoryPath.Fits(hundred + "a").ShouldBeFalse();
        CategoryPath.Fits($"{hundred} > {hundred}").ShouldBeTrue();
        CategoryPath.Fits($"Hair > {hundred}a").ShouldBeFalse();
    }
}