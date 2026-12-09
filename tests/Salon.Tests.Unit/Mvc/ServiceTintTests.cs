using Salon.Web.Framework.Ui;

namespace Salon.Tests.Unit.Mvc;

/// <summary>
/// Which variation of the salon's colour a service's letter tile wears on <c>/book</c> (ADR 0133): steady, spread, one
/// per category.
/// </summary>
public class ServiceTintTests
{
    /// <summary>
    /// Fixed values, so a variation never changes between processes, servers or releases (a hash that changed per
    /// process, such as <see cref="string.GetHashCode()"/>, would fail here on the next run). The values were worked out
    /// apart from the code: the first four bytes of SHA-256 of the lower-cased name, little-endian, modulo 4, plus 1.
    /// </summary>
    [Theory]
    [InlineData("Hair", 2)]
    [InlineData("Kids", 3)]
    [InlineData("Men", 1)]
    [InlineData("Women", 3)]
    [InlineData("Brows", 2)]
    [InlineData("Eyelashes", 1)]
    [InlineData("Waxing", 4)]
    [InlineData("Beauty", 2)]
    [InlineData("Nails", 2)]
    [InlineData("Treatments", 4)]
    [InlineData("Rzęsy", 1)]
    [InlineData("Brwi", 4)]
    public void A_name_always_has_the_same_tint(string name, int tint)
    {
        ServiceTint.Of(name).ShouldBe(tint);
        ServiceTint.Of(name).ShouldBe(ServiceTint.Of(name), "the same on every call");
    }

    [Fact]
    public void Case_and_surrounding_spaces_do_not_change_a_tint()
    {
        ServiceTint.Of("  hAIR ").ShouldBe(ServiceTint.Of("Hair"));
    }

    [Fact]
    public void Typical_category_names_spread_over_the_set()
    {
        string[] names = ["Hair", "Kids", "Men", "Women", "Brows", "Eyelashes", "Waxing", "Beauty", "Nails", "Massage", "Facials", "Makeup", "Barber", "Treatments"];

        var tints = names.Select(ServiceTint.Of).ToList();

        tints.ShouldAllBe(t => t >= 1 && t <= ServiceTint.Count);
        tints.Distinct().Count().ShouldBe(ServiceTint.Count, "fourteen names use every variation, not one or two");
        tints.GroupBy(t => t).Max(g => g.Count()).ShouldBeLessThanOrEqualTo(5, "no variation takes most of the list");
    }

    [Fact]
    public void The_pilot_salons_categories_never_put_two_alike_side_by_side()
    {
        // Studio 20's categories in the order the whole list shows them (Hair's subcategories, then the rest).
        string[] order = ["Kids", "Men", "Women", "Brows", "Eyelashes", "Waxing", "Beauty"];

        var tints = order.Select(ServiceTint.Of).ToList();

        tints.Zip(tints.Skip(1)).ShouldAllBe(pair => pair.First != pair.Second);
    }

    [Fact]
    public void Services_of_one_category_share_its_tint_whatever_they_are_called()
    {
        ServiceTint.For("Brows", "Brow shape").ShouldBe(ServiceTint.For("Brows", "Lash lift"));
        ServiceTint.For("Brows", "Brow shape").ShouldBe(ServiceTint.Of("Brows"));
    }

    [Fact]
    public void A_service_without_a_category_takes_its_own_names_tint()
    {
        ServiceTint.For(null, "Gel manicure").ShouldBe(4);
        ServiceTint.For(" ", "Cut and blow-dry").ShouldBe(2);
        ServiceTint.For(null, null).ShouldBeInRange(1, ServiceTint.Count);
    }
}