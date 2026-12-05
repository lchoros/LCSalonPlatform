using NodaTime;
using Salon.Core.Catalog;

namespace Salon.Tests.Unit.Catalog;

/// <summary>
/// Two levels of categories (ADR 0101): the order (parents, each followed by its subcategories), the rule that only a
/// top-level category holds subcategories, "within a category", a parent switched off hiding its subcategories, the
/// picker's labels, and how the lists group and filter with subcategories.
/// </summary>
public class CategoryTreeTests
{
    private static readonly ServiceCategory Hair = new() { Name = "Hair", SortOrder = 1 };
    private static readonly ServiceCategory Brows = new() { Name = "Brows", SortOrder = 2 };
    private static readonly ServiceCategory Women = new() { Name = "Women", SortOrder = 2, ParentId = Hair.Id };
    private static readonly ServiceCategory Men = new() { Name = "Men", SortOrder = 1, ParentId = Hair.Id };
    private static readonly ServiceCategory Kids = new() { Name = "Kids", SortOrder = 3, ParentId = Hair.Id, IsActive = false };

    private static readonly ServiceCategory[] All = [Women, Brows, Kids, Hair, Men];

    [Fact]
    public void Each_top_level_category_is_followed_by_its_subcategories_in_their_order()
    {
        var tree = new CategoryTree(All);

        tree.Tops.Select(c => c.Name).ShouldBe(["Hair", "Brows"]);
        tree.Ordered.Select(c => c.Name).ShouldBe(["Hair", "Men", "Women", "Kids", "Brows"]);
        tree.ChildrenOf(Hair.Id).Select(c => c.Name).ShouldBe(["Men", "Women", "Kids"]);
        tree.ChildrenOf(Brows.Id).ShouldBeEmpty();
        tree.ChildrenOf(Men.Id).ShouldBeEmpty();
    }

    [Fact]
    public void Only_a_top_level_category_can_hold_subcategories()
    {
        CategoryTree.CanHoldSubcategories(Hair).ShouldBeTrue();
        CategoryTree.CanHoldSubcategories(Women).ShouldBeFalse("two levels only: a subcategory has no children");
        CategoryTree.CanHoldSubcategories(null).ShouldBeFalse("an unknown or another salon's category is no parent");
    }

    [Fact]
    public void A_subcategory_knows_its_parent_and_its_top()
    {
        var tree = new CategoryTree(All);

        tree.ParentOf(Women).ShouldBe(Hair);
        tree.ParentOf(Hair).ShouldBeNull();
        tree.TopOf(Women).ShouldBe(Hair);
        tree.TopOf(Brows).ShouldBe(Brows);
    }

    [Fact]
    public void Within_a_category_means_the_category_or_one_of_its_subcategories()
    {
        var tree = new CategoryTree(All);

        tree.IsWithin(Hair.Id, Hair.Id).ShouldBeTrue();
        tree.IsWithin(Women.Id, Hair.Id).ShouldBeTrue();
        tree.IsWithin(Women.Id, Women.Id).ShouldBeTrue();
        tree.IsWithin(Hair.Id, Women.Id).ShouldBeFalse();
        tree.IsWithin(Brows.Id, Hair.Id).ShouldBeFalse();
        tree.IsWithin(null, Hair.Id).ShouldBeFalse();
    }

    [Fact]
    public void A_parent_switched_off_hides_its_subcategories_and_restoring_it_brings_them_back()
    {
        var hair = new ServiceCategory { Name = "Hair", SortOrder = 1, IsActive = false };
        var women = new ServiceCategory { Name = "Women", SortOrder = 1, ParentId = hair.Id };

        new CategoryTree([hair, women]).IsShown(women).ShouldBeFalse();
        hair.IsActive = true;
        new CategoryTree([hair, women]).IsShown(women).ShouldBeTrue();
        new CategoryTree(All).IsShown(Kids).ShouldBeFalse("its own switch is off");
    }

    [Fact]
    public void The_picker_offers_shown_categories_labelled_with_their_parent_and_keeps_the_services_own()
    {
        var tree = new CategoryTree(All);

        tree.Options().Select(o => (o.Label, o.IsSubcategory)).ShouldBe([("Hair", false), ("Hair › Men", true), ("Hair › Women", true), ("Brows", false)]);
        tree.Options(Kids.Id).Select(o => o.Label).ShouldBe(["Hair", "Hair › Men", "Hair › Women", "Hair › Kids", "Brows"]);
        tree.Options().Select(o => o.Id).ShouldBe([Hair.Id, Men.Id, Women.Id, Brows.Id]);
    }

    [Fact]
    public void A_subcategory_whose_parent_is_unknown_or_itself_a_subcategory_stands_at_the_top_rather_than_vanish()
    {
        var orphan = new ServiceCategory { Name = "Orphan", SortOrder = 9, ParentId = Guid.CreateVersion7() };
        var third = new ServiceCategory { Name = "Third", SortOrder = 8, ParentId = Women.Id };

        var tree = new CategoryTree([Hair, Women, orphan, third]);

        tree.Ordered.Select(c => c.Name).ShouldBe(["Hair", "Women", "Third", "Orphan"]);
        tree.ParentOf(third).ShouldBeNull();
        tree.Label(orphan).ShouldBe("Orphan");
    }

    [Fact]
    public void Grouping_puts_a_subcategorys_services_after_its_parents_and_names_the_parent()
    {
        var services = new[] { Service("Brow tint", 1, Brows.Id), Service("Ladies cut", 2, Women.Id), Service("Beard", 3, Men.Id), Service("Consultation", 4, Hair.Id) };

        var groups = ServiceGrouping.Group(services, All);

        groups.Select(g => g.Category!.Name).ShouldBe(["Hair", "Men", "Women", "Brows"]);
        groups.Select(g => g.Parent?.Name).ShouldBe([null, "Hair", "Hair", null]);
        groups.Select(g => g.Top!.Name).ShouldBe(["Hair", "Hair", "Hair", "Brows"]);
    }

    [Fact]
    public void Narrowed_to_a_top_level_category_the_catalogue_keeps_its_subcategories_and_to_a_subcategory_only_that()
    {
        var services = new[] { Service("Brow tint", 1, Brows.Id), Service("Ladies cut", 2, Women.Id), Service("Beard", 3, Men.Id), Service("Consultation", 4, Hair.Id) };

        ServiceCatalogue.Entries(services, All, Hair.Id).Select(e => e.Title).ShouldBe(["Consultation", "Beard", "Ladies cut"]);
        ServiceCatalogue.Entries(services, All, Women.Id).Select(e => e.Title).ShouldBe(["Ladies cut"]);
        var entry = ServiceCatalogue.Entries(services, All, Women.Id).Single();
        (entry.Category, entry.Parent, entry.Top).ShouldBe((Women, Hair, Hair));
    }

    [Fact]
    public void The_filter_offers_top_level_categories_and_under_a_chosen_one_its_shown_subcategories_with_services()
    {
        var services = new[] { Service("Brow tint", 1, Brows.Id), Service("Ladies cut", 2, Women.Id), Service("Kids cut", 3, Kids.Id), Service("Consultation", 4, Hair.Id) };
        var groups = ServiceGrouping.Group(services, All);

        var none = CategoryFilter.For(groups, All, null);
        none.Tops.Select(c => c.Name).ShouldBe(["Hair", "Brows"]);
        (none.Top, none.Subcategory, none.NarrowTo).ShouldBe((null, null, null));
        none.Subcategories.ShouldBeEmpty();

        var hair = CategoryFilter.For(groups, All, Hair.Id);
        hair.Top.ShouldBe(Hair);
        hair.Subcategories.Select(c => c.Name).ShouldBe(["Women"], "Men has no services and Kids is switched off");
        (hair.Subcategory, hair.NarrowTo).ShouldBe((null, Hair.Id));

        var women = CategoryFilter.For(groups, All, Women.Id);
        (women.Top, women.Subcategory, women.NarrowTo).ShouldBe((Hair, Women, Women.Id));

        var kids = CategoryFilter.For(groups, All, Kids.Id);
        (kids.Top, kids.Subcategory, kids.NarrowTo).ShouldBe((Hair, null, Hair.Id), "a subcategory the row does not offer chooses its parent");

        CategoryFilter.For(groups, All, Brows.Id).Subcategories.ShouldBeEmpty();
        CategoryFilter.For(groups, All, Guid.CreateVersion7()).Top.ShouldBeNull("an id the salon does not have chooses nothing");
    }

    [Fact]
    public void A_top_level_category_whose_services_all_sit_in_subcategories_is_still_offered()
    {
        var groups = ServiceGrouping.Group([Service("Ladies cut", 1, Women.Id)], All);

        CategoryFilter.For(groups, All, null).Tops.ShouldBe([Hair]);
    }

    private static Service Service(string name, int sortOrder, Guid categoryId)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), SortOrder = sortOrder, CategoryId = categoryId };
}