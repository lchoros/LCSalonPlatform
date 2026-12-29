using System.Net;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// ADR 0171: online the salon's own "how far ahead" holds, for a crafted request too; a visit the desk booked further ahead
/// is still its client's to see, move nearer and cancel.
/// </summary>
public partial class PublicBookingTests
{
    [Fact]
    public async Task A_crafted_booking_past_the_salons_days_is_refused()
    {
        await SaveSettingsAsync(_studio.Id, s =>
        {
            s.MaxAdvanceDays = 30;
            s.RequireSmsVerification = false;
        });
        using var client = factory.ClientFor(HostA);
        var today = _day.PlusDays(-1);

        // The details are asked for a time in reach, and another one is posted with them.
        foreach (var (day, status) in new[] { (today.PlusDays(31), HttpStatusCode.OK), (today.PlusDays(200), HttpStatusCode.OK), (today.PlusDays(30), HttpStatusCode.Redirect) })
        {
            var page = await GetAsync(client, DetailsPath(At(10, 0), _annaId));
            var response = await PostAsync(client, $"/book/{_serviceId}/details", Fields(On(day, 10), _annaId), page);
            var landed = response.StatusCode == HttpStatusCode.Redirect ? response.Headers.Location!.OriginalString : string.Empty;
            landed.Contains("/book/done/", StringComparison.Ordinal).ShouldBe(status == HttpStatusCode.Redirect, $"{Iso(day)}: {response.StatusCode} {landed}");
        }

        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(On(today.PlusDays(30), 10));
    }

    [Fact]
    public async Task A_visit_booked_past_the_salons_days_is_moved_nearer_by_its_client()
    {
        await SaveSettingsAsync(_studio.Id, s => s.MaxAdvanceDays = 30);
        using var client = factory.ClientFor(HostA);
        var (appointment, donePath) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        var today = _day.PlusDays(-1);
        var far = On(today.PlusDays(200), 10);
        await MoveAtTheDeskAsync(appointment.Id, far);
        var changePath = $"/book/change/{appointment.PublicToken}";

        (await GetAsync(client, donePath)).ShouldContain(LocalDateText(today.PlusDays(200)));

        // It opens on the last days the salon takes, the nearest to the visit, with times to choose.
        var page = await GetAsync(client, changePath);
        DayDates(page).ShouldBe([Iso(today.PlusDays(28)), Iso(today.PlusDays(29)), Iso(today.PlusDays(30))]);
        ChosenDay(page).ShouldBe(Iso(today.PlusDays(28)));
        page.ShouldContain(SlotButton(On(today.PlusDays(28), 11)));
        page.ShouldContain("data-testid=\"earlier-days\"");
        page.ShouldNotContain("data-testid=\"later-days\"");

        // Its own far day is out of reach for a crafted change as well.
        var refused = await PostChangeAsync(client, changePath, On(today.PlusDays(200), 11), _annaId, page);
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"change-message\"");
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(far);

        var moved = await PostChangeAsync(client, changePath, On(today.PlusDays(28), 11), _annaId, page);
        WebUtility.HtmlDecode(await moved.Content.ReadAsStringAsync()).ShouldContain("Your appointment has been moved.");
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(On(today.PlusDays(28), 11));
    }

    [Fact]
    public async Task A_visit_booked_past_the_salons_days_is_cancelled_by_its_client()
    {
        using var client = factory.ClientFor(HostA);
        var (appointment, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        await MoveAtTheDeskAsync(appointment.Id, On(_day.PlusDays(300), 10));
        var cancelPath = $"/book/cancel/{appointment.PublicToken}";

        await PostAsync(client, cancelPath, [], await GetAsync(client, cancelPath));

        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Status.ShouldBe(AppointmentStatus.CancelledByClient);
    }

    /// <summary>Whatever a row in the database says, the pages work: a number outside 1 to 365 counts as the nearest of the two.</summary>
    [Theory]
    [InlineData("-5", 1)]
    [InlineData("0", 1)]
    [InlineData("5000", 365)]
    [InlineData("2147483647", 365)]
    public async Task A_stored_number_out_of_bounds_counts_as_the_nearest_allowed_one(string stored, int days)
    {
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<ISettingService>().SetRawAsync("BookingSettings.MaxAdvanceDays", stored);
        }

        using var client = factory.ClientFor(HostA);
        var last = _day.PlusDays(-1 + days);

        var page = await GetAsync(client, $"/book/{_serviceId}?staff=any&from={Iso(last)}&date={Iso(last)}");

        DayDates(page).Last().ShouldBe(Iso(last));
        page.ShouldNotContain("data-testid=\"later-days\"");
        page.ShouldContain("data-testid=\"slot\"");
    }

    private static string LocalDateText(LocalDate day) => day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    private async Task MoveAtTheDeskAsync(Guid appointmentId, Instant start)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await scope.ServiceProvider.GetRequiredService<Salon.Services.Appointments.IBookingService>()
            .MoveAsync(appointmentId, _annaId, start, audience: Salon.Services.Availability.GapAudience.Desk);
    }
}