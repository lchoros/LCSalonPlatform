using Salon.Mobile.Core.Api;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>
/// The app's own switch for several services in one visit (ADR 0115, the owner 2026-12-09: "disable add another service
/// on maui"). Off, the app offers one service a visit whatever the salon answers; on, it follows the salon as before.
/// The other tests run with it on (Harness), so what it switches stays covered.
/// </summary>
public class SeveralServicesSwitchTests
{
    [Fact]
    public void The_switch_is_off_unless_the_app_is_built_with_it_on()
    {
        new SalonAppOptions { BaseAddress = Harness.Host }.SeveralServices.ShouldBeFalse();
    }

    [Fact]
    public async Task Switched_off_a_salon_that_allows_several_gets_no_add_and_a_second_service_is_refused()
    {
        var app = new Harness(severalServices: false);
        app.Server.Salon.SeveralServices.ShouldBeTrue();
        var screen = await app.LoadedTimeAsync(Sample.Beard);
        await screen.PickTimeAsync(screen.Times[0]);
        screen.CanContinue.ShouldBeTrue();

        screen.ShowAddService.ShouldBeFalse();
        screen.CanAddService.ShouldBeFalse();
        app.Session.CanHoldAnotherService.ShouldBeFalse();

        await screen.AddServiceAsync();
        app.Session.IsAdding.ShouldBeFalse();
        app.Navigator.Shown.ShouldBeEmpty();

        app.Session.AddService(Sample.Cut).ShouldBeFalse();
        app.Session.Parts.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Switched_on_the_app_follows_the_salon_and_a_second_service_goes_in()
    {
        var app = new Harness(severalServices: true);
        var screen = await app.LoadedTimeAsync(Sample.Beard);
        await screen.PickTimeAsync(screen.Times[0]);

        screen.ShowAddService.ShouldBeTrue();
        screen.CanAddService.ShouldBeTrue();

        await screen.AddServiceAsync();
        app.Session.IsAdding.ShouldBeTrue();
        app.Navigator.Shown.ShouldBe([FakeNavigator.Services]);

        app.Session.AddService(Sample.Cut).ShouldBeTrue();
        app.Session.Parts.Count.ShouldBe(2);
    }
}