using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Screens.Services;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>
/// The service list's categories as the web's tiles (ADR 0101, 0114, 0119): the top-level categories in the first
/// row, a category's subcategories in a second, headings when a category with subcategories is chosen and none of
/// them is, and counts on every chip under the current search. The pictures and the letters beside the rows (ADR 0100).
/// Against a server from before ADR 0119, the list stays as it was: flat chips from the category names and letters.
/// </summary>
public class ServiceCategoriesTests
{
    private static readonly Guid Wash = Id(1);
    private static readonly Guid GirlsCut = Id(2);
    private static readonly Guid BoysCut = Id(3);
    private static readonly Guid MensCut = Id(4);
    private static readonly Guid KeratinShort = Id(5);
    private static readonly Guid KeratinLong = Id(6);
    private static readonly Guid BrowTint = Id(7);
    private static readonly Guid Beard = Id(8);
    private static readonly Guid Gift = Id(9);

    [Fact]
    public async Task The_first_row_is_all_popular_and_the_top_level_categories_in_the_salons_order()
    {
        var screen = await LoadedAsync(Catalogue());

        screen.Chips.Select(c => c.Label).ShouldBe(["All", "Popular", "Hair", "Brows", "Men"]);
        screen.Chips.Single(c => c.IsSelected).Key.ShouldBe(FilterChip.AllKey);
        screen.Subchips.ShouldBeEmpty();
        screen.HasSubchips.ShouldBeFalse();
        screen.Rows.Select(r => r.Heading).ShouldAllBe(h => h == null, "the whole list has no headings");
    }

    [Fact]
    public async Task A_category_with_subcategories_adds_a_second_row_and_shows_them_under_headings_its_own_first()
    {
        var screen = await LoadedAsync(Catalogue());

        screen.SelectChip(Chip(screen, "Hair"));

        screen.Chips.Single(c => c.IsSelected).Label.ShouldBe("Hair");
        screen.Subchips.Select(c => c.Label).ShouldBe(["All Hair", "Kids", "Men", "Women"]);
        screen.Subchips.Single(c => c.IsSelected).Label.ShouldBe("All Hair");
        screen.HasSubchips.ShouldBeTrue();
        screen.Rows.Select(r => r.Name).ShouldBe(["Wash", "Girl's cut", "Boy's cut", "Men's cut", "Keratin"]);
        screen.Rows.Select(r => r.Heading).ShouldBe([null, "Kids", null, "Men", "Women"]);
    }

    [Fact]
    public async Task A_subcategory_narrows_without_headings_and_keeps_its_parent_chosen()
    {
        var screen = await LoadedAsync(Catalogue());
        screen.SelectChip(Chip(screen, "Hair"));

        screen.SelectChip(screen.Subchips.Single(c => c.Label == "Kids"));

        screen.Rows.Select(r => r.Name).ShouldBe(["Girl's cut", "Boy's cut"]);
        screen.Rows.ShouldAllBe(r => r.Heading == null);
        screen.Chips.Single(c => c.IsSelected).Label.ShouldBe("Hair");
        screen.Subchips.Single(c => c.IsSelected).Label.ShouldBe("Kids");

        // "All Hair" widens again, with the headings.
        screen.SelectChip(screen.Subchips[0]);
        screen.Rows.Count.ShouldBe(5);
        screen.Rows[1].Heading.ShouldBe("Kids");
    }

    [Fact]
    public async Task A_subcategory_named_like_a_top_level_category_is_not_that_category()
    {
        var screen = await LoadedAsync(Catalogue());

        screen.SelectChip(Chip(screen, "Men"));

        screen.Rows.Select(r => r.Name).ShouldBe(["Beard trim"]);
        screen.Subchips.ShouldBeEmpty();

        screen.SelectChip(Chip(screen, "Hair"));
        screen.SelectChip(screen.Subchips.Single(c => c.Label == "Men"));
        screen.Rows.Select(r => r.Name).ShouldBe(["Men's cut"]);
    }

    [Fact]
    public async Task Another_first_row_chip_popular_or_show_all_drops_the_second_row()
    {
        var screen = await LoadedAsync(Catalogue());
        screen.SelectChip(Chip(screen, "Hair"));
        screen.SelectChip(screen.Subchips.Single(c => c.Label == "Kids"));

        screen.SelectChip(Chip(screen, "Brows"));
        screen.Subchips.ShouldBeEmpty();
        screen.Rows.Select(r => r.Name).ShouldBe(["Brow tint"]);

        screen.SelectChip(Chip(screen, "Hair"));
        screen.Subchips.Single(c => c.IsSelected).Label.ShouldBe("All Hair", "a category chosen again starts with all of it");

        screen.SelectChip(screen.Chips.Single(c => c.Key == FilterChip.PopularKey));
        screen.Subchips.ShouldBeEmpty();
        screen.Rows.Select(r => r.Name).ShouldBe(["Wash"]);

        screen.SelectChip(Chip(screen, "Hair"));
        screen.SelectChip(screen.Subchips.Single(c => c.Label == "Kids"));
        screen.ClearFilters();
        screen.Subchips.ShouldBeEmpty();
        screen.Rows.Count.ShouldBe(8);
    }

    [Fact]
    public async Task Every_chip_counts_its_rows_a_service_with_options_once()
    {
        var screen = await LoadedAsync(Catalogue());

        Counts(screen.Chips).ShouldBe([("All", 8), ("Popular", 1), ("Hair", 5), ("Brows", 1), ("Men", 1)]);
        screen.Chips.ShouldAllBe(c => !c.IsPale);

        screen.SelectChip(Chip(screen, "Hair"));
        Counts(screen.Subchips).ShouldBe([("All Hair", 5), ("Kids", 2), ("Men", 1), ("Women", 1)]);
        Counts(screen.Chips).ShouldBe([("All", 8), ("Popular", 1), ("Hair", 5), ("Brows", 1), ("Men", 1)], "the counts do not depend on the chip chosen");
    }

    [Fact]
    public async Task The_counts_follow_the_search_and_a_chip_with_nothing_stays_pale()
    {
        var screen = await LoadedAsync(Catalogue());
        screen.SelectChip(Chip(screen, "Hair"));

        screen.SearchText = "cut";

        Counts(screen.Chips).ShouldBe([("All", 3), ("Popular", 0), ("Hair", 3), ("Brows", 0), ("Men", 0)]);
        screen.Chips.Where(c => c.IsPale).Select(c => c.Label).ShouldBe(["Popular", "Brows", "Men"]);
        Counts(screen.Subchips).ShouldBe([("All Hair", 3), ("Kids", 2), ("Men", 1), ("Women", 0)]);
        screen.Subchips.Single(c => c.IsPale).Label.ShouldBe("Women");
        // A subcategory with nothing found has no heading.
        screen.Rows.Select(r => (r.Name, r.Heading)).ShouldBe([("Girl's cut", "Kids"), ("Boy's cut", null), ("Men's cut", "Men")]);

        screen.SearchText = string.Empty;
        screen.Chips.ShouldAllBe(c => !c.IsPale);
    }

    [Fact]
    public async Task A_search_finds_a_subcategorys_services_by_their_parents_name()
    {
        var screen = await LoadedAsync(Catalogue());

        screen.SearchText = "hair";

        screen.Rows.Select(r => r.Name).ShouldBe(["Wash", "Girl's cut", "Boy's cut", "Men's cut", "Keratin"]);
    }

    [Fact]
    public async Task A_chip_says_its_count_in_words_in_both_languages()
    {
        var screen = await LoadedAsync(Catalogue());
        Chip(screen, "Hair").Description.ShouldBe("Hair, 5 services");
        Chip(screen, "Brows").Description.ShouldBe("Brows, 1 service");

        var polish = new Harness();
        polish.Server.Salon = Sample.Salon("pl-PL", "PLN");
        polish.Server.Services = Catalogue();
        var polishScreen = await LoadedAsync(polish);
        Chip(polishScreen, "Hair").Description.ShouldBe("Hair, usługi: 5");
        Chip(polishScreen, "Brows").Description.ShouldBe("Brows, 1 usługa");
        polishScreen.SelectChip(Chip(polishScreen, "Hair"));
        polishScreen.Subchips[0].Label.ShouldBe("Hair: wszystkie");
        polishScreen.Chips[0].Label.ShouldBe("Wszystkie");
    }

    [Fact]
    public async Task A_row_shows_its_picture_on_the_salons_host_or_its_letter()
    {
        var screen = await LoadedAsync(Catalogue());

        var tint = screen.Rows.Single(r => r.Name == "Brow tint");
        tint.PhotoUrl.ShouldBe(new Uri("https://studio.example.com/service-photo/7?v=1"));
        tint.Letter.ShouldBe("B");
        var wash = screen.Rows.Single(r => r.Name == "Wash");
        wash.PhotoUrl.ShouldBeNull();
        wash.Letter.ShouldBe("W");
        // A group takes the picture of its first option that has one, as on the web.
        screen.Rows.Single(r => r.Name == "Keratin").PhotoUrl.ShouldBe(new Uri("https://studio.example.com/service-photo/6?v=2"));
    }

    [Theory]
    [InlineData("HAIR KIDS 21: Boy's Haircut", "B")]
    [InlineData("gel manicure", "G")]
    [InlineData("  łydki", "Ł")]
    [InlineData("CODE:", "C")]
    [InlineData("", "·")]
    public void The_letter_is_the_first_of_the_title_after_any_code_as_on_the_web(string title, string letter)
    {
        ServiceRow.LetterOf(title).ShouldBe(letter);
    }

    [Fact]
    public async Task A_group_row_shows_the_range_of_its_prices_and_how_many_options_in_both_languages()
    {
        var screen = await LoadedAsync(Catalogue());

        var keratin = screen.Rows.Single(r => r.Name == "Keratin");
        keratin.PriceText.ShouldBe("£90.00 – £140.00", "the dearest is the long option's dearest price");
        keratin.OptionsSummary.ShouldBe("Options: 2");
        keratin.Options.Select(o => o.PriceText).ShouldBe(["£90.00", "from £110.00"]);

        var polish = new Harness();
        polish.Server.Salon = Sample.Salon("pl-PL", "PLN");
        polish.Server.Services = Catalogue();
        var polishKeratin = (await LoadedAsync(polish)).Rows.Single(r => r.Name == "Keratin");
        polishKeratin.PriceText.ShouldBe("90,00\u00A0zł – 140,00\u00A0zł");
        polishKeratin.OptionsSummary.ShouldBe("Warianty: 2");
    }

    [Fact]
    public async Task Without_the_new_fields_the_list_is_as_before_flat_chips_and_letters()
    {
        var app = new Harness();
        app.Server.Services = [.. Catalogue().Select(s => s with { ParentCategoryName = null, PhotoUrl = null, HighestPrice = null })];
        var screen = await LoadedAsync(app);

        // Every category name is a chip of its own, in the order it first comes; the two "Men" are one, as before.
        screen.Chips.Select(c => c.Label).ShouldBe(["All", "Popular", "Hair", "Kids", "Men", "Women", "Brows"]);
        screen.SelectChip(Chip(screen, "Hair"));
        screen.Subchips.ShouldBeEmpty();
        screen.Rows.Select(r => r.Name).ShouldBe(["Wash"]);
        screen.Rows.ShouldAllBe(r => r.Heading == null);

        screen.ClearFilters();
        screen.Rows.ShouldAllBe(r => r.PhotoUrl == null && r.Letter.Length == 1);
        // A dearer price is not known: the group says "from" its cheapest, as before.
        screen.Rows.Single(r => r.Name == "Keratin").PriceText.ShouldBe("from £90.00");
    }

    private static List<ServiceItem> Catalogue()
    {
        return
        [
            new ServiceItem(Wash, "Wash", null, 15, 8m, false, "Hair", null, null, true),
            new ServiceItem(GirlsCut, "Girl's cut", null, 30, 15m, false, "Kids", null, null, false, "Hair"),
            new ServiceItem(BoysCut, "Boy's cut", null, 30, 13m, false, "Kids", null, null, false, "Hair"),
            new ServiceItem(MensCut, "Men's cut", null, 30, 18m, false, "Men", null, null, false, "Hair"),
            new ServiceItem(KeratinShort, "Keratin: short", null, 90, 90m, false, "Women", "Keratin", "Short", false, "Hair"),
            new ServiceItem(KeratinLong, "Keratin: long", null, 120, 110m, true, "Women", "Keratin", "Long", false, "Hair", "/service-photo/6?v=2", 140m),
            new ServiceItem(BrowTint, "Brow tint", null, 20, 12m, false, "Brows", null, null, false, null, "/service-photo/7?v=1"),
            new ServiceItem(Beard, "Beard trim", null, 20, 10m, false, "Men", null, null, false),
            new ServiceItem(Gift, "Gift card", null, 5, 25m, false, null, null, null, false),
        ];
    }

    private static async Task<ServicesScreen> LoadedAsync(List<ServiceItem> services)
    {
        var app = new Harness();
        app.Server.Services = services;
        return await LoadedAsync(app);
    }

    private static async Task<ServicesScreen> LoadedAsync(Harness app)
    {
        var screen = app.ServicesScreen();
        await screen.LoadAsync();
        return screen;
    }

    private static FilterChip Chip(ServicesScreen screen, string label)
    {
        return screen.Chips.Single(c => c.Label == label);
    }

    private static List<(string, int)> Counts(IEnumerable<FilterChip> chips)
    {
        return [.. chips.Select(c => (c.Label, c.Count))];
    }

    private static Guid Id(int n)
    {
        return new Guid($"0190e000-0000-7000-8000-{n:D12}");
    }
}