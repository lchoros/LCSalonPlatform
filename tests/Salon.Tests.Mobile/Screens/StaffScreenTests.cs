using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>The staff step after the service (ADR 0104): Service → Staff → Time → Your details.</summary>
public class StaffScreenTests
{
    [Fact]
    public async Task It_asks_who_with_offering_anyone_first_then_each_person_who_does_the_service()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.Title.ShouldBe("Who would you like?");
        screen.ServiceName.ShouldBe("Cut");
        screen.PriceText.ShouldBe("£45.00");
        screen.DurationText.ShouldBe("45 min");
        screen.Choices.Select(c => c.Name).ShouldBe(["Anyone available", "Anna", "Ben"]);
        screen.Choices[0].IsAnyone.ShouldBeTrue();
        screen.Choices[0].Value.ShouldBe(BookingApi.AnyStaff);
        screen.Choices[0].Lead.ShouldBe("The first free person");
        screen.Choices[1].Value.ShouldBe(Sample.Anna.ToString());
        screen.Choices[1].PhotoUrl.ShouldBe(new Uri("https://studio.example.com/media/staff/anna.jpg"));
        screen.Choices[2].PhotoUrl.ShouldBeNull();
        app.Navigator.Shown.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_asks_without_a_time_so_everyone_who_does_the_service_is_offered()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        app.Session.Date = "2026-11-27";
        app.Session.Start = "2026-11-27T09:00:00Z";
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        app.Api.LastAvailability.Start.ShouldBeNull();
        app.Api.LastAvailability.Parts.ShouldBe([new VisitPartRequest(Sample.Cut, null)]);
    }

    [Fact]
    public async Task Anyone_available_answers_and_goes_on_to_the_time()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();
        await screen.LoadAsync();

        await screen.ChooseAsync(screen.Choices[0]);

        app.Session.Parts.ShouldBe([new VisitPartRequest(Sample.Cut, BookingApi.AnyStaff)]);
        app.Navigator.Shown.ShouldBe([FakeNavigator.Time]);
    }

    [Fact]
    public async Task A_person_answers_and_goes_on_to_the_time()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();
        await screen.LoadAsync();

        await screen.ChooseAsync(screen.Choices.Single(c => c.Name == "Ben"));

        app.Session.Parts.ShouldBe([new VisitPartRequest(Sample.Cut, Sample.Ben.ToString())]);
        app.Navigator.Last.ShouldBe(FakeNavigator.Time);
    }

    [Fact]
    public async Task Where_one_person_does_the_service_there_is_nothing_to_ask_and_the_step_is_skipped()
    {
        var app = new Harness();
        app.Visit(Sample.Beard);
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        app.Navigator.Shown.ShouldBe([FakeNavigator.Time]);
        app.Session.Parts.ShouldBe([new VisitPartRequest(Sample.Beard, null)]);
    }

    [Fact]
    public async Task Where_nobody_does_the_service_the_step_is_skipped_too()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        app.Api.OnAvailability = (_, _) => Task.FromResult(ApiResult.Ok(Sample.Answer([
            new VisitPartItem(Sample.Cut, "Cut", 45, 45m, false, null, true, false, [], null, null),
        ])));
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        app.Navigator.Shown.ShouldBe([FakeNavigator.Time]);
    }

    [Fact]
    public async Task An_answer_already_given_skips_the_step()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        app.Session.SetStaff(0, Sample.Anna.ToString());
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        app.Navigator.Shown.ShouldBe([FakeNavigator.Time]);
    }

    [Fact]
    public async Task An_added_service_gets_its_own_question_and_the_answer_goes_to_that_service()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        app.Session.SetStaff(0, Sample.Anna.ToString());
        app.Session.Date = "2026-11-27";
        app.Session.Start = "2026-11-27T09:00:00Z";
        app.Session.AddService(Sample.Colour).ShouldBeTrue();
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.Title.ShouldBe("Who would you like for Colour?");
        screen.ServiceName.ShouldBe("Colour");
        app.Api.AvailabilityRequests[0].Parts.ShouldBe([new VisitPartRequest(Sample.Cut, Sample.Anna.ToString()), new VisitPartRequest(Sample.Colour, null)]);

        await screen.ChooseAsync(screen.Choices.Single(c => c.Name == "Ben"));

        app.Session.Parts.ShouldBe([new VisitPartRequest(Sample.Cut, Sample.Anna.ToString()), new VisitPartRequest(Sample.Colour, Sample.Ben.ToString())]);
        app.Session.Start.ShouldBe("2026-11-27T09:00:00Z");
        app.Navigator.Last.ShouldBe(FakeNavigator.Time);
    }

    [Fact]
    public async Task Where_people_charge_differently_each_row_says_that_persons_own_price_and_length()
    {
        var app = new Harness();
        app.Server.Offers[(Sample.Colour, Sample.Anna)] = (60m, 60);
        app.Server.Offers[(Sample.Colour, Sample.Ben)] = (72.5m, 75);
        app.Visit(Sample.Colour);
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.PriceText.ShouldBe("from £60.00");
        var anna = screen.Choices.Single(c => c.Name == "Anna");
        var ben = screen.Choices.Single(c => c.Name == "Ben");
        anna.PriceText.ShouldBe("£60.00");
        anna.DurationText.ShouldBe("60 min");
        ben.PriceText.ShouldBe("£72.50");
        ben.DurationText.ShouldBe("75 min");
        screen.Choices[0].PriceText.ShouldBeNull();
        app.Api.AvailabilityRequests.Select(r => r.Parts[0].Staff).ShouldBe([null, Sample.Anna.ToString(), Sample.Ben.ToString()], ignoreOrder: true);
    }

    [Fact]
    public async Task Where_everybody_charges_the_same_no_person_is_asked_for_a_price()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.Choices.ShouldAllBe(c => c.PriceText == null && c.DurationText == null);
        app.Api.AvailabilityRequests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_person_whose_price_could_not_be_read_is_still_offered()
    {
        var app = new Harness();
        app.Visit(Sample.Colour);
        app.Api.OnAvailability = (request, _) => Task.FromResult(request.Parts[0].Staff is null
            ? ApiResult.Ok(app.Server.Availability(request))
            : ApiResult.Offline<Availability>());
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.HasError.ShouldBeFalse();
        screen.Choices.Select(c => c.Name).ShouldBe(["Anyone available", "Anna", "Ben"]);
        screen.Choices.ShouldAllBe(c => c.PriceText == null);
    }

    [Fact]
    public async Task Back_from_the_first_service_is_the_service_list_with_nothing_kept()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();
        await screen.LoadAsync();

        await screen.BackAsync();

        app.Session.Parts.ShouldBeEmpty();
        app.Session.IsAdding.ShouldBeFalse();
        app.Navigator.Last.ShouldBe(FakeNavigator.Services);
    }

    [Fact]
    public async Task Back_from_an_added_service_is_the_list_that_adds_without_it()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        app.Session.SetStaff(0, Sample.Anna.ToString());
        app.Session.Start = "2026-11-26T09:00:00Z";
        app.Session.AddService(Sample.Colour).ShouldBeTrue();
        var screen = app.StaffScreen();
        await screen.LoadAsync();

        await screen.BackAsync();

        app.Session.Parts.ShouldBe([new VisitPartRequest(Sample.Cut, Sample.Anna.ToString())]);
        app.Session.Start.ShouldBe("2026-11-26T09:00:00Z");
        app.Session.IsAdding.ShouldBeTrue();
        app.Navigator.Last.ShouldBe(FakeNavigator.Services);
    }

    [Fact]
    public async Task Offline_says_so_and_retry_asks_again()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        app.Api.OnAvailability = (_, _) => Task.FromResult(ApiResult.Offline<Availability>());
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.HasError.ShouldBeTrue();
        screen.ErrorMessage.ShouldBe(app.Text["Common.Offline"]);
        screen.Choices.ShouldBeEmpty();
        app.Navigator.Shown.ShouldBeEmpty();

        app.Api.OnAvailability = (request, _) => Task.FromResult(ApiResult.Ok(app.Server.Availability(request)));
        await screen.RetryAsync();

        screen.HasError.ShouldBeFalse();
        screen.Choices.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Without_a_service_it_goes_back_to_the_list()
    {
        var app = new Harness();
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        app.Navigator.Shown.ShouldBe([FakeNavigator.Services]);
        app.Api.AvailabilityRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Coming_back_to_the_step_for_a_new_visit_asks_about_the_new_service()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();
        await screen.LoadAsync();
        await screen.ChooseAsync(screen.Choices[1]);

        app.Visit(Sample.Colour);
        await screen.LoadAsync();

        screen.ServiceName.ShouldBe("Colour");
        screen.Choices.Select(c => c.Name).ShouldBe(["Anyone available", "Anna", "Ben"]);
        app.Session.Parts.ShouldBe([new VisitPartRequest(Sample.Colour, null)]);
    }

    [Fact]
    public async Task It_speaks_polish_for_a_polish_salon()
    {
        var app = new Harness();
        app.Server.Salon = Sample.Salon("pl-PL", "PLN");
        app.Visit(Sample.Cut);
        var screen = app.StaffScreen();

        await screen.LoadAsync();

        screen.Title.ShouldBe("Do kogo chcesz się umówić?");
        screen.Choices[0].Name.ShouldBe("Dowolna osoba");
        screen.Choices[0].Lead.ShouldBe("Pierwsza wolna osoba");
    }
}