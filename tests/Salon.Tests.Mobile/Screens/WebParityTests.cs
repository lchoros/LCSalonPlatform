using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Screens;
using Salon.Mobile.Core.Screens.Details;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>
/// What the app says as the web's phone booking pages say it (ADR 0118): who with in the details summary, and the step
/// counted from the staff step ("Step 1 of 3" to "Step 3 of 3").
/// </summary>
public class WebParityTests
{
    [Fact]
    public async Task The_summary_names_the_person_chosen()
    {
        var screen = await DetailsAsync(new Harness(), (Sample.Cut, Sample.Anna.ToString()));

        screen.StaffText.ShouldBe("Anna");
    }

    [Fact]
    public async Task The_summary_says_anyone_available_where_nobody_is_named()
    {
        var screen = await DetailsAsync(new Harness(), (Sample.Cut, BookingApi.AnyStaff));

        screen.StaffText.ShouldBe("Anyone available");
    }

    [Fact]
    public async Task The_summary_names_the_one_person_the_server_named_where_there_was_nobody_else()
    {
        var screen = await DetailsAsync(new Harness(), (Sample.Beard, null));

        screen.StaffText.ShouldBe("Ben");
    }

    [Fact]
    public async Task Several_services_name_one_person_once_and_otherwise_each_in_order()
    {
        (await DetailsAsync(new Harness(), (Sample.Cut, Sample.Ben.ToString()), (Sample.Beard, null))).StaffText.ShouldBe("Ben");
        (await DetailsAsync(new Harness(), (Sample.Cut, Sample.Anna.ToString()), (Sample.Beard, null))).StaffText.ShouldBe("Anna, Ben");
        (await DetailsAsync(new Harness(), (Sample.Cut, BookingApi.AnyStaff), (Sample.Beard, null))).StaffText.ShouldBe("Anyone available, Ben");
        (await DetailsAsync(new Harness(), (Sample.Cut, BookingApi.AnyStaff), (Sample.Colour, BookingApi.AnyStaff))).StaffText.ShouldBe("Anyone available");
    }

    [Fact]
    public async Task The_summary_says_who_with_in_polish_too()
    {
        var app = new Harness();
        app.Server.Salon = Sample.Salon("pl-PL", "PLN");

        var screen = await DetailsAsync(app, (Sample.Cut, BookingApi.AnyStaff));

        screen.StaffText.ShouldBe("Dowolna osoba");
        screen.Text[TextKeys.DetailsStaff].ShouldBe("Z kim");
        screen.StepText.ShouldBe("Krok 3 z 3");
    }

    [Fact]
    public async Task The_steps_are_counted_from_the_staff_step_as_on_the_web_phone_pages()
    {
        var app = new Harness();
        app.Visit(Sample.Cut);
        var staff = app.StaffScreen();
        await staff.LoadAsync();
        staff.StepText.ShouldBe("Step 1 of 3");

        var time = app.TimeScreen();
        await time.LoadAsync();
        time.StepText.ShouldBe("Step 2 of 3");

        var details = await DetailsAsync(new Harness(), (Sample.Cut, Sample.Anna.ToString()));
        details.StepText.ShouldBe("Step 3 of 3");
    }

    [Fact]
    public async Task The_time_is_step_2_of_3_even_where_the_staff_step_was_skipped()
    {
        var app = new Harness();

        var time = await app.LoadedTimeAsync(Sample.Beard);

        time.StepText.ShouldBe("Step 2 of 3");
    }

    [Fact]
    public void Three_steps_staff_time_details()
    {
        BookingSteps.Count.ShouldBe(3);
        new[] { BookingSteps.Staff, BookingSteps.Time, BookingSteps.Details }.ShouldBe([1, 2, 3]);
    }

    /// <summary>A visit of these services with these answers to "who with" (null: none said), a time, Continue, and the details screen loaded.</summary>
    private static async Task<DetailsScreen> DetailsAsync(Harness app, params (Guid Service, string? Staff)[] parts)
    {
        var time = await app.LoadedTimeAsync([.. parts.Select(p => p.Service)]);
        foreach (var (service, staff) in parts)
        {
            if (staff is not null)
            {
                await time.ChooseStaffAsync(Harness.StaffOf(time, service, staff));
            }
        }

        await time.PickTimeAsync(time.Times[1]);
        time.CanContinue.ShouldBeTrue();
        await time.ContinueAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Details);

        var screen = app.DetailsScreen();
        await screen.LoadAsync();
        return screen;
    }
}
