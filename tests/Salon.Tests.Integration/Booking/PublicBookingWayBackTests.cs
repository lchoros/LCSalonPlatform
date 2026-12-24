using System.Net;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Services.Booking;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The way back after a booking (ADR 0151): the browser that has just booked a visit and returns to its details lands
/// on the confirmation, and the form sent again sends no second code. Only for that visit, only while it stands, and
/// only in that browser: a typed number never says whether somebody has a visit.
/// </summary>
public partial class PublicBookingTests
{
    [Fact]
    public async Task Going_back_to_the_details_of_a_booked_visit_shows_the_confirmation_and_sends_no_second_code()
    {
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        var form = await GetAsync(client, details);
        var (_, done) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        factory.Sms.Clear();

        var back = await client.GetAsync(new Uri(details, UriKind.Relative));
        var sentAgain = await PostAsync(client, $"/book/{_serviceId}/details", Fields(At(10, 0), _annaId), form);

        back.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        back.Headers.Location!.OriginalString.ShouldBe(done);
        sentAgain.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        sentAgain.Headers.Location!.OriginalString.ShouldBe(done);
        factory.Sms.Messages.ShouldBeEmpty("the visit is booked: there is nothing to confirm");
        (await VerificationsAsync(_studio.Id)).ShouldHaveSingleItem();
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_visit_booked_with_anyone_is_recognised_whoever_was_picked()
    {
        using var client = factory.ClientFor(HostA);
        var (_, done) = await BookThroughTheFlowAsync(client, At(10, 0));

        var back = await client.GetAsync(new Uri(DetailsPath(At(10, 0), null), UriKind.Relative));

        back.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        back.Headers.Location!.OriginalString.ShouldBe(done);
    }

    [Fact]
    public async Task The_details_and_the_code_page_are_never_kept_so_Back_asks_the_salon_again()
    {
        using var client = factory.ClientFor(HostA);

        var details = await client.GetAsync(new Uri(DetailsPath(At(10, 0), _annaId), UriKind.Relative));
        var verify = await client.GetAsync(new Uri(await StartAsync(client, Fields(At(10, 0), _annaId)), UriKind.Relative));

        details.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        verify.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Another_time_another_person_and_another_browser_still_get_the_step()
    {
        using var client = factory.ClientFor(HostA);
        await BookThroughTheFlowAsync(client, At(10, 0), _annaId);

        (await GetAsync(client, DetailsPath(At(11, 0), _annaId))).ShouldContain("data-testid=\"submit-confirm\"", Case.Sensitive, "a second visit at another time");
        (await GetAsync(client, DetailsPath(At(10, 0), _tomId))).ShouldContain("data-testid=\"submit-confirm\"", Case.Sensitive, "somebody else in the family, with Tom");

        using var stranger = factory.ClientFor(HostA);
        (await GetAsync(stranger, DetailsPath(At(10, 0), _annaId))).ShouldContain("name=\"FirstName\"", Case.Sensitive, "another browser learns nothing");
    }

    [Fact]
    public async Task A_cancelled_visit_can_be_booked_again_at_the_same_time()
    {
        using var client = factory.ClientFor(HostA);
        var (appointment, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var cancelled = await scope.ServiceProvider.GetRequiredService<IPublicBookingService>().CancelByTokenAsync(appointment.PublicToken);
            cancelled.Outcome.ShouldBe(PublicCancellationOutcome.Cancelled);
        }

        var again = await GetAsync(client, DetailsPath(At(10, 0), _annaId));

        again.ShouldContain("data-testid=\"submit-confirm\"");
    }

    [Fact]
    public async Task With_verification_switched_off_the_way_back_leads_to_the_confirmation_too()
    {
        await SaveSettingsAsync(_studio.Id, s => s.RequireSmsVerification = false);
        using var client = factory.ClientFor(HostA);
        var booked = await PostDetailsAsync(client, Fields(At(10, 0), _annaId));

        var back = await client.GetAsync(new Uri(DetailsPath(At(10, 0), _annaId), UriKind.Relative));

        back.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        back.Headers.Location.ShouldBe(booked.Headers.Location);
    }

    [Fact]
    public async Task The_signed_in_button_pressed_twice_shows_the_confirmation_twice()
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        using var client = factory.ClientFor(HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        await SignInFromAsync(client, details, Phone, PhoneE164, stay: false);
        var page = await GetAsync(client, details);
        var fields = new Dictionary<string, string> { ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)), ["StaffMemberId"] = _annaId.ToString() };

        var first = await PostAsync(client, $"/book/{_serviceId}/confirm", new(fields), page);
        var second = await PostAsync(client, $"/book/{_serviceId}/confirm", new(fields), page);

        first.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        second.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        second.Headers.Location.ShouldBe(first.Headers.Location);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem();
    }
}
