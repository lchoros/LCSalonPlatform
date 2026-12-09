using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Look;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Look;

/// <summary>The app wears the salon's own button colour (ADR 0122): purple, or the last one remembered, until it answers.</summary>
public class SalonLookTests
{
    [Fact]
    public void Before_the_salon_answers_a_first_start_wears_the_purple()
    {
        var app = new Harness();

        var look = new SalonLook(app.Session, new ColourMemoryForThisRun());

        look.Palette.ShouldBeSameAs(BrandPalettes.Purple);
    }

    [Fact]
    public void Before_the_salon_answers_a_later_start_wears_the_colour_remembered()
    {
        var app = new Harness();
        var memory = new ColourMemoryForThisRun();
        memory.Remember("sage");

        var look = new SalonLook(app.Session, memory);

        look.Palette.ShouldBeSameAs(BrandPalettes.Sage);
    }

    [Fact]
    public void A_remembered_name_the_app_no_longer_knows_is_the_purple()
    {
        var app = new Harness();
        var memory = new ColourMemoryForThisRun();
        memory.Remember("teal");

        new SalonLook(app.Session, memory).Palette.ShouldBeSameAs(BrandPalettes.Purple);
    }

    [Fact]
    public async Task The_service_list_puts_on_the_salons_colour_and_remembers_it_for_the_next_start()
    {
        var app = new Harness();
        app.Server.Salon = Sample.Salon() with { ButtonColour = "sage" };
        var memory = new ColourMemoryForThisRun();
        var look = new SalonLook(app.Session, memory);
        var changes = 0;
        look.Changed += (_, _) => changes++;

        await app.ServicesScreen().LoadAsync();

        look.Palette.ShouldBeSameAs(BrandPalettes.Sage);
        changes.ShouldBe(1);
        memory.Recall().ShouldBe("sage");
    }

    [Fact]
    public async Task The_same_answer_again_changes_nothing_and_a_new_colour_is_put_on_again()
    {
        var app = new Harness();
        app.Server.Salon = Sample.Salon() with { ButtonColour = "rose" };
        var memory = new ColourMemoryForThisRun();
        var look = new SalonLook(app.Session, memory);
        var changes = new List<string>();
        look.Changed += (_, _) => changes.Add(look.Palette.Name);
        var screen = app.ServicesScreen();
        await screen.LoadAsync();

        app.Session.SetServices(app.Server.ServiceList());
        changes.ShouldBe(["rose"]);

        // The owner picks another colour on the web: the next answer brings it.
        app.Server.Salon = Sample.Salon() with { ButtonColour = "charcoal" };
        app.Session.SetServices(app.Server.ServiceList());

        changes.ShouldBe(["rose", "charcoal"]);
        look.Palette.ShouldBeSameAs(BrandPalettes.Charcoal);
        memory.Recall().ShouldBe("charcoal");
    }

    [Fact]
    public void A_remembered_colour_the_salon_has_since_changed_gives_way_to_its_answer()
    {
        var app = new Harness();
        var memory = new ColourMemoryForThisRun();
        memory.Remember("blue");
        var look = new SalonLook(app.Session, memory);
        var changes = 0;
        look.Changed += (_, _) => changes++;

        app.Session.SetServices(new ServiceList(Sample.Salon() with { ButtonColour = "purple" }, []));

        look.Palette.ShouldBeSameAs(BrandPalettes.Purple);
        changes.ShouldBe(1);
        memory.Recall().ShouldBe("purple");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("teal")]
    public void An_older_server_or_a_colour_the_app_does_not_know_is_the_purple(string? sent)
    {
        var app = new Harness();
        var memory = new ColourMemoryForThisRun();
        memory.Remember("sage");
        var look = new SalonLook(app.Session, memory);

        app.Session.SetServices(new ServiceList(Sample.Salon() with { ButtonColour = sent }, []));

        look.Palette.ShouldBeSameAs(BrandPalettes.Purple);
        memory.Recall().ShouldBe("purple");
    }

    [Fact]
    public async Task No_answer_from_the_salon_keeps_what_was_worn()
    {
        var app = new Harness();
        app.Api.OnServices = () => ApiResult.Offline<ServiceList>();
        var memory = new ColourMemoryForThisRun();
        memory.Remember("lavender");
        var look = new SalonLook(app.Session, memory);

        await app.ServicesScreen().LoadAsync();

        look.Palette.ShouldBeSameAs(BrandPalettes.Lavender);
    }

    [Fact]
    public void The_resources_it_replaces_are_the_ten_brand_keys()
    {
        BrandPalettes.Sage.Resources.Select(r => r.Key).ShouldBe(["Brand", "BrandStrong", "BrandBright", "BrandDeep", "BrandLine", "BrandEdge", "BrandSoft", "BrandMist", "BrandPale", "OnBrand"]);
        BrandPalettes.Sage.Resources[0].Value.ShouldBe("#406D59");
    }

}