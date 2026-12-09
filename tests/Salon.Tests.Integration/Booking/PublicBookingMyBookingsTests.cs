using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The booking's own code is a sign-in (ADR 0102, and ADR 0113 relies on it): the phone that has just booked opens
/// "My bookings" with the new visit on it, without another text message. With the flag off there is no such page.
/// </summary>
public partial class PublicBookingTests
{
    [Fact]
    public async Task The_phone_that_entered_the_booking_code_opens_my_bookings_without_another_text()
    {
        using var client = factory.ClientFor(HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        var booked = await PostCodeAsync(client, verifyPath, factory.Sms.LastCodeFor(PhoneE164)!);
        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await booked.Content.ReadAsStringAsync());
        var textsAfterBooking = factory.Sms.Messages.Count;

        var visits = await client.GetAsync(new Uri("/my-bookings", UriKind.Relative));

        visits.StatusCode.ShouldBe(HttpStatusCode.OK, "the code that booked also signed this browser in");
        var page = WebUtility.HtmlDecode(await visits.Content.ReadAsStringAsync());
        page.ShouldContain("data-testid=\"portal-visit\"");
        page.ShouldContain("data-testid=\"portal-visit-service\">Cut<");
        factory.Sms.Messages.Count.ShouldBe(textsAfterBooking, "no code was texted to open the list");
        textsAfterBooking.ShouldBe(1, "the booking's own code and nothing else");

        // Off: the same booking signs nobody in and the page does not exist.
        using var off = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:ClientPortal"] = "false" })));
        using var visitor = off.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{HostA}") });
        visitor.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        var offPath = (await PostAsync(visitor, $"/book/{_serviceId}/details", Fields(At(11, 0), _annaId), await GetAsync(visitor, DetailsPath(At(11, 0), _annaId)))).Headers.Location!.OriginalString;
        var offBooked = await PostCodeAsync(visitor, offPath, off.Services.GetRequiredService<RecordingSmsSender>().LastCodeFor(PhoneE164)!);
        offBooked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await visitor.GetAsync(new Uri("/my-bookings", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}