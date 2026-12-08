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
        app.Staff.Choices.Single(c => c.Name == "Chloe Evans").PriceText.ShouldBe("£45.00");
        app.Staff.Choices.Single(c => c.Name == "Anna Kowalska").PriceText.ShouldBe("£38.00");
        await app.Staff.ChooseAsync(app.Staff.Choices.Single(c => c.Name == "Chloe Evans"));
        app.Navigator.Last.ShouldBe(FakeNavigator.Time);

        await app.Time.LoadAsync();
        app.Time.Cards.ShouldHaveSingleItem().StaffText.ShouldBe("Chloe Evans");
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

    private sealed class DemoApp
    {
        public DemoApp()
        {
            var api = new DemoBookingApi(new FixedClock(Now));
            var session = new BookingSession(new() { BaseAddress = new Uri("https://demo.salon.test/") });
            var text = new AppText();
            Services = new ServicesScreen(api, Navigator, session, text);
            Staff = new StaffScreen(api, Navigator, session, text);
            Time = new TimeScreen(api, Navigator, session, text);
            Details = new DetailsScreen(api, Navigator, session, text);
            Code = new CodeScreen(api, Navigator, session, text);
            Done = new DoneScreen(api, Navigator, session, text);
        }

        public FakeNavigator Navigator { get; } = new();

        public ServicesScreen Services { get; }

        public StaffScreen Staff { get; }

        public TimeScreen Time { get; }

        public DetailsScreen Details { get; }

        public CodeScreen Code { get; }

        public DoneScreen Done { get; }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return now;
        }
    }
}