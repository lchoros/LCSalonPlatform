using Salon.Mobile.Core.Booking;
using Salon.Mobile.Core.Demo;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Screens.Code;
using Salon.Mobile.Core.Screens.Details;
using Salon.Mobile.Core.Screens.Done;
using Salon.Mobile.Core.Screens.Services;
using Salon.Mobile.Core.Screens.Staff;
using Salon.Mobile.Core.Screens.Time;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Demo;

/// <summary>The demo mode (docs/mobile/RUNNING.md): the real screen models through whole bookings against the made-up salon.</summary>
public class DemoBookingTests
{
    // Monday 7 December 2026, 08:00 in London: the salon's day ahead is open.
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_client_books_a_person_of_their_choice_from_the_service_list_to_the_confirmation()
    {
        var app = new DemoApp();

        await app.Services.LoadAsync();
        app.Services.SalonName.ShouldBe("Studio Lumen");
        await app.Services.ChooseServiceAsync(app.Services.Rows.Single(r => r.Name == DemoBookingApi.Cut.Name).OnlyOption!);
        app.Navigator.Last.ShouldBe(FakeNavigator.Staff);

        await app.Staff.LoadAsync();
        app.Staff.Choices.Select(c => c.Name).ShouldBe(["Anyone available", "Anna Kowalska", "Beth Morgan", "Chloe Evans"]);
        await app.Staff.ChooseAsync(app.Staff.Choices.Single(c => c.Name == "Chloe Evans"));
        app.Navigator.Last.ShouldBe(FakeNavigator.Time);

        await app.Time.LoadAsync();
        // Chloe charges more: her own price is said here, on the time screen, not on the staff step.
        app.Time.Cards.ShouldHaveSingleItem().StaffText.ShouldBe("Chloe Evans");
        app.Time.Cards[0].PriceText.ShouldBe("£45.00");
        app.Time.Times.ShouldNotBeEmpty();
        await app.Time.PickTimeAsync(app.Time.Times[0]);
        app.Time.CanContinue.ShouldBeTrue();
        await app.Time.ContinueAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Details);

        await app.Details.LoadAsync();
        app.Details.FirstName = "Jo";
        app.Details.LastName = "Bloggs";
        app.Details.Phone = "07700 900123";
        await app.Details.SubmitAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);

        await app.Code.LoadAsync();
        app.Code.Code = DemoBookingApi.RightCode;
        await app.Code.VerifyAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Done);

        await app.Done.LoadAsync();
        app.Done.HasVisit.ShouldBeTrue();
        app.Done.ServiceName.ShouldBe(DemoBookingApi.Cut.Name);
        app.Done.StaffName.ShouldBe("Chloe Evans");
        app.Done.PriceText.ShouldBe("£45.00");
        app.Done.ManageUrl.ShouldNotBeNull().Host.ShouldBe("demo.salon.test");
    }

    [Fact]
    public async Task The_demo_list_has_a_category_with_two_subcategories_pictures_and_letters()
    {
        var app = new DemoApp();
        await app.Services.LoadAsync();

        app.Services.Chips.Select(c => c.Label).ShouldBe(["All", "Popular", "Hair", "Nails", "Brows"]);
        app.Services.SelectChip(app.Services.Chips.Single(c => c.Label == "Hair"));
        app.Services.Subchips.Select(c => c.Label).ShouldBe(["All Hair", "Women", "Men"]);
        app.Services.Rows.Select(r => (r.Name, r.Heading)).ShouldBe([("Colour", null), (DemoBookingApi.Cut.Name, "Women"), (DemoBookingApi.MensCut.Name, "Men")]);
        // Chloe charges more for what is priced "from": the row of options says the whole range, as the web does.
        app.Services.Rows[0].PriceText.ShouldBe("£55.00 – £147.00");

        app.Services.ClearFilters();
        var pictured = app.Services.Rows.Where(r => r.PhotoUrl is not null).Select(r => r.Name).ToList();
        pictured.ShouldBe([DemoBookingApi.Manicure.Name, DemoBookingApi.Brows.Name]);
        app.Services.Rows.Where(r => r.PhotoUrl is null).ShouldAllBe(r => r.Letter.Length == 1);
        foreach (var address in app.Services.Rows.Select(r => r.PhotoUrl).OfType<Uri>())
        {
            // A plain picture made in code, carried in its address: nothing is fetched and nothing leaves the phone.
            address.Scheme.ShouldBe("data");
            var bytes = Convert.FromBase64String(address.OriginalString[(address.OriginalString.IndexOf(',', StringComparison.Ordinal) + 1)..]);
            bytes[..8].ShouldBe(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        }
    }

    [Fact]
    public void The_demo_picture_is_a_whole_png()
    {
        var png = DemoPictures.Png(4, 3, (x, y) => ((byte)(x * 60), (byte)(y * 80), 200));

        png[..8].ShouldBe(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var chunks = new List<(string Type, byte[] Data)>();
        var at = 8;
        while (at < png.Length)
        {
            var length = (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3];
            chunks.Add((System.Text.Encoding.ASCII.GetString(png, at + 4, 4), png[(at + 8)..(at + 8 + length)]));
            at += 12 + length;
        }

        chunks.Select(c => c.Type).ShouldBe(["IHDR", "IDAT", "IEND"]);
        chunks[0].Data.ShouldBe(new byte[] { 0, 0, 0, 4, 0, 0, 0, 3, 8, 2, 0, 0, 0 }, "4 by 3, 8-bit RGB");
        // The end chunk is always the same twelve bytes, its checksum included: the checksum is computed right.
        png[^12..].ShouldBe(new byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 });

        using var pixels = new System.IO.Compression.ZLibStream(new MemoryStream(chunks[1].Data), System.IO.Compression.CompressionMode.Decompress);
        using var raw = new MemoryStream();
        pixels.CopyTo(raw);
        var rows = raw.ToArray();
        rows.Length.ShouldBe(3 * (1 + (4 * 3)));
        rows[(1 * 13)..(2 * 13)].ShouldBe(new byte[] { 0, 0, 80, 200, 60, 80, 200, 120, 80, 200, 180, 80, 200 }, "the second line, unfiltered");
    }

    [Fact]
    public async Task A_service_one_person_does_skips_the_staff_step()
    {
        var app = new DemoApp();
        await app.Services.LoadAsync();

        await app.Services.ChooseServiceAsync(app.Services.Rows.Single(r => r.Name == DemoBookingApi.Brows.Name).OnlyOption!);
        await app.Staff.LoadAsync();

        app.Navigator.Shown.ShouldBe([FakeNavigator.Staff, FakeNavigator.Time]);
        await app.Time.LoadAsync();
        app.Time.Cards.ShouldHaveSingleItem().StaffRequired.ShouldBeFalse();
    }

    [Fact]
    public async Task A_wrong_code_costs_an_attempt()
    {
        var app = new DemoApp();
        await app.Services.LoadAsync();
        await app.Services.ChooseServiceAsync(app.Services.Rows.Single(r => r.Name == DemoBookingApi.Brows.Name).OnlyOption!);
        await app.Time.LoadAsync();
        await app.Time.PickTimeAsync(app.Time.Times[0]);
        await app.Time.ContinueAsync();
        await app.Details.LoadAsync();
        app.Details.FirstName = "Jo";
        app.Details.LastName = "Bloggs";
        app.Details.Phone = "07700 900123";
        await app.Details.SubmitAsync();
        await app.Code.LoadAsync();

        app.Code.Code = "000000";
        await app.Code.VerifyAsync();

        app.Code.CodeError.ShouldBe("That code isn't right. You have 4 attempts left.");
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);
    }

    [Fact]
    public async Task The_demo_sends_a_code_again_by_the_servers_rule()
    {
        var app = new DemoApp();
        await app.Services.LoadAsync();
        await app.Services.ChooseServiceAsync(app.Services.Rows.Single(r => r.Name == DemoBookingApi.Brows.Name).OnlyOption!);
        await app.Time.LoadAsync();
        await app.Time.PickTimeAsync(app.Time.Times[^1]);
        await app.Time.ContinueAsync();
        await app.Details.LoadAsync();
        app.Details.FirstName = "Jo";
        app.Details.LastName = "Bloggs";
        app.Details.Phone = "07700 900123";
        await app.Details.SubmitAsync();
        await app.Code.LoadAsync();
        app.Code.CanSendAgain.ShouldBeFalse();

        for (var i = 0; i < 2; i++)
        {
            app.Clock.Move(TimeSpan.FromMinutes(1));
            app.Code.Tick();
            app.Code.CanSendAgain.ShouldBeTrue();
            await app.Code.SendAgainAsync();
            app.Code.AgainMessage.ShouldNotBeNull().ShouldStartWith("We've sent a new code");
        }

        app.Code.OffersAgain.ShouldBeFalse("three codes in an hour, the first one included");
        app.Code.Code = DemoBookingApi.RightCode;
        await app.Code.VerifyAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Done);
    }

    private sealed class DemoApp
    {
        public DemoApp()
        {
            var api = new DemoBookingApi(Clock);
            var session = new BookingSession(new() { BaseAddress = new Uri("https://demo.salon.test/"), SeveralServices = true });
            var text = new AppText();
            Services = new ServicesScreen(api, Navigator, session, text);
            Staff = new StaffScreen(api, Navigator, session, text);
            Time = new TimeScreen(api, Navigator, session, text);
            Details = new DetailsScreen(api, Navigator, session, text);
            Code = new CodeScreen(api, Navigator, session, text, Clock);
            Done = new DoneScreen(api, Navigator, session, text);
        }

        public MovingClock Clock { get; } = new(Now);

        public FakeNavigator Navigator { get; } = new();

        public ServicesScreen Services { get; }

        public StaffScreen Staff { get; }

        public TimeScreen Time { get; }

        public DetailsScreen Details { get; }

        public CodeScreen Code { get; }

        public DoneScreen Done { get; }
    }
}