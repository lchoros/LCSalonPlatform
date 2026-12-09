using NodaTime;
using Salon.Core.Catalog;

namespace Salon.Tests.Unit.Catalog;

/// <summary>
/// The two pure rules behind the filtered service list (ADR 0114): how many entries each tile would show, and a chosen
/// category's entries split under the headings of its subcategories.
/// </summary>
public class CatalogueTilesTests
{
    private static readonly ServiceCategory Hair = new() { Name = "Hair", SortOrder = 1 };
    private static readonly ServiceCategory Women = new() { Name = "Women", SortOrder = 1, ParentId = Hair.Id };
    private static readonly ServiceCategory Men = new() { Name = "Men", SortOrder = 2, ParentId = Hair.Id };
    private static readonly ServiceCategory Brows = new() { Name = "Brows", SortOrder = 2 };
    private static readonly ServiceCategory[] Categories = [Hair, Women, Men, Brows];

    private static readonly Service[] Services =
    [
        Service("Consultation", Hair, 1),
        Service("Ladies cut", Women, 2),
        Variant("Ladies colour", "Short", Women, 3),
        Variant("Ladies colour", "Long", Women, 4),
        Service("Gents cut", Men, 5),
        Service("Brow tint", Brows, 6),
        Service("Gift wrapping", null, 7),
    ];

    [Fact]
    public void A_category_counts_its_own_entries_and_those_of_its_subcategories()
    {
        var counts = CatalogueCounts.Count(ServiceCatalogue.Entries(Services, Categories));

        counts.Total.ShouldBe(6, "two variants are one entry, as the list shows them");
        counts.For(Hair.Id).ShouldBe(4);
        counts.For(Women.Id).ShouldBe(2);
        counts.For(Men.Id).ShouldBe(1);
        counts.For(Brows.Id).ShouldBe(1);
        counts.For(Guid.NewGuid()).ShouldBe(0, "a category with nothing listed counts none");
    }

    [Fact]
    public void Counts_follow_the_search_they_are_given()
    {
        var counts = CatalogueCounts.Count(ServiceCatalogue.Entries(Services, Categories, search: "cut"));

        counts.Total.ShouldBe(2);
        counts.For(Hair.Id).ShouldBe(2);
        counts.For(Women.Id).ShouldBe(1);
        counts.For(Men.Id).ShouldBe(1);
        counts.For(Brows.Id).ShouldBe(0);
    }

    [Fact]
    public void The_admin_list_counts_services_so_each_variant_counts_as_the_card_it_is()
    {
        var counts = CatalogueCounts.CountServices(ServiceCatalogue.Entries(Services, Categories));
        var colour = CatalogueCounts.CountServices(ServiceCatalogue.Entries(Services, Categories, search: "colour"));

        counts.Total.ShouldBe(7);
        counts.For(Hair.Id).ShouldBe(5);
        counts.For(Women.Id).ShouldBe(3);
        counts.For(Brows.Id).ShouldBe(1);
        (colour.Total, colour.For(Hair.Id), colour.For(Brows.Id)).ShouldBe((2, 2, 0));
    }

    [Fact]
    public void Under_its_subcategories_a_category_lists_what_is_filed_directly_under_it_first_without_a_heading()
    {
        // Out of the catalogue's order on purpose: the rule, not the input order, puts the parent's own services first.
        var hair = ServiceCatalogue.Entries(Services, Categories, Hair.Id);
        var shuffled = new[] { hair[1], hair[0], hair[3], hair[2] };

        var sections = CatalogueSections.BySubcategory(shuffled);

        sections.Select(s => $"{s.Subcategory?.Name ?? "-"}: {string.Join(", ", s.Entries.Select(e => e.Title))}").ShouldBe(
        [
            "-: Consultation",
            "Women: Ladies cut, Ladies colour",
            "Men: Gents cut",
        ]);
    }

    [Fact]
    public void A_subcategory_without_an_entry_has_no_heading_and_nothing_at_all_has_no_section()
    {
        var found = ServiceCatalogue.Entries(Services, Categories, Hair.Id, "gents");

        CatalogueSections.BySubcategory(found).Select(s => s.Subcategory?.Name).ShouldBe(["Men"]);
        CatalogueSections.BySubcategory([]).ShouldBeEmpty();
    }

    [Fact]
    public void One_section_without_a_heading_holds_a_list_that_is_not_split()
    {
        var all = ServiceCatalogue.Entries(Services, Categories);

        var sections = CatalogueSections.Whole(all);

        sections.ShouldHaveSingleItem().Subcategory.ShouldBeNull();
        sections[0].Entries.ShouldBe(all);
        CatalogueSections.Whole([]).ShouldBeEmpty();
    }

    private static Service Service(string name, ServiceCategory? category, int sortOrder)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = category?.Id };

    private static Service Variant(string group, string label, ServiceCategory category, int sortOrder)
    {
        var service = Service(group + ServiceRules.VariantSeparator + label, category, sortOrder);
        service.VariantGroup = group;
        service.VariantLabel = label;
        return service;
    }
}