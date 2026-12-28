using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;
using Salon.Web.Framework.Booking.Details;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The salon switches a service or a person off while a client is booking it, or has a visit of it: the client is told
/// in plain words and can go on, and never meets the error page.
/// </summary>
public partial class PublicBookingTests
{
    private const string NotOffered = "can no longer be booked online";

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Switched_off_while_the_code_was_on_its_way_is_said_and_leads_back_to_the_services(bool service, bool withAnna)
    {
        using var client = factory.ClientFor(HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), withAnna ? _annaId : null));
        var page = await GetAsync(client, verifyPath);
        var code = factory.Sms.LastCodeFor(PhoneE164).ShouldNotBeNull();
        await SwitchOffAsync(service);

        var response = await PostAsync(client, verifyPath, new() { ["Code"] = code }, page);

        await ShouldSayNotOfferedAsync(response, "verify-message", "start-again");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
        // The way back works: the list of services is open, also when the service itself has no page any more.
        await GetAsync(client, "/book");
    }

    [Fact]
    public async Task The_button_pressed_twice_for_a_service_switched_off_gives_the_same_answer()
    {
        using var client = factory.ClientFor(HostA);
        var verifyPath = await StartAsync(client, Fields(At(10, 0), _annaId));
        var page = await GetAsync(client, verifyPath);
        var code = factory.Sms.LastCodeFor(PhoneE164).ShouldNotBeNull();
        await SwitchOffAsync(service: true);

        await PostAsync(client, verifyPath, new() { ["Code"] = code }, page);
        var second = await PostAsync(client, verifyPath, new() { ["Code"] = code }, page);

        await ShouldSayNotOfferedAsync(second, "verify-message", "start-again");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Switched_off_at_the_moment_of_a_booking_without_a_code_is_said_on_the_form(bool service)
    {
        await SaveSettingsAsync(_studio.Id, s => s.RequireSmsVerification = false);
        var meanwhile = new AfterSummaryBehavior();
        await using var host = HostWith(meanwhile);
        using var client = ClientOf(host, HostA);
        var page = await GetAsync(client, DetailsPath(At(10, 0), _annaId));
        meanwhile.Then = () => SwitchOffAsync(service);

        var response = await PostAsync(client, $"/book/{_serviceId}/details", Fields(At(10, 0), _annaId), page);

        await ShouldSayNotOfferedAsync(response, "slot-taken", "pick-again");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
        (await ClientsAsync(_studio.Id)).ShouldBeEmpty("nothing of a refused booking is kept");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Switched_off_at_the_moment_a_signed_in_client_books_is_said_on_the_last_step(bool service)
    {
        await CreateClientAsync(_studio.Id, "Olivia", "Brown", Phone);
        var meanwhile = new AfterSummaryBehavior();
        await using var host = HostWith(meanwhile);
        using var client = ClientOf(host, HostA);
        var details = DetailsPath(At(10, 0), _annaId);
        await SignInFromAsync(client, details, Phone, PhoneE164, stay: false);
        var page = await GetAsync(client, details);
        meanwhile.Then = () => SwitchOffAsync(service);

        var fields = new Dictionary<string, string> { ["Start"] = InstantPattern.ExtendedIso.Format(At(10, 0)), ["StaffMemberId"] = _annaId.ToString() };
        var response = await PostAsync(client, $"/book/{_serviceId}/confirm", fields, page);

        var html = await ShouldSayNotOfferedAsync(response, "slot-taken", "pick-again");
        html.ShouldContain("data-testid=\"signed-in-name\">Olivia Brown<");
        (await AppointmentsAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_visit_of_a_service_switched_off_cannot_be_moved_online_and_can_still_be_cancelled()
    {
        using var client = factory.ClientFor(HostA);
        var (appointment, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        var changePath = $"/book/change/{appointment.PublicToken}";
        var cancelPath = $"/book/cancel/{appointment.PublicToken}";
        var before = await GetAsync(client, changePath);
        await SwitchOffAsync(service: true);

        ShouldSayItStays(await GetAsync(client, changePath), cancelPath);
        ShouldSayItStays(await GetAsync(client, $"{changePath}?date={Iso(_day)}&staff=any"), cancelPath);

        // A page opened before, pressed after: the same answer, and the visit stays where it was.
        foreach (var staffId in new Guid?[] { _annaId, null })
        {
            var refused = await PostChangeAsync(client, changePath, At(11, 0), staffId, before);
            refused.StatusCode.ShouldBe(HttpStatusCode.OK);
            ShouldSayItStays(WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), cancelPath);
        }

        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Start.ShouldBe(At(10, 0));

        var cancelled = await PostAsync(client, cancelPath, [], await GetAsync(client, cancelPath));
        cancelled.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AppointmentsAsync(_studio.Id)).ShouldHaveSingleItem().Status.ShouldBe(AppointmentStatus.CancelledByClient);
    }

    private static void ShouldSayItStays(string html, string cancelPath)
    {
        html.ShouldContain("Your visit is still booked");
        html.ShouldContain("contact the salon");
        html.ShouldContain($"href=\"{cancelPath}\" data-testid=\"cancel-instead\"");
        html.ShouldNotContain("data-testid=\"change-form\"");
    }

    /// <summary>A normal page with the sentence, and the way on leading to the list of services.</summary>
    private static async Task<string> ShouldSayNotOfferedAsync(HttpResponseMessage response, string messageId, string linkId)
    {
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        response.StatusCode.ShouldBe(HttpStatusCode.OK, html);
        html.ShouldContain($"data-testid=\"{messageId}\"");
        html.ShouldContain(NotOffered);
        html.ShouldNotContain("just been taken");
        html.ShouldContain($"href=\"/book\" data-testid=\"{linkId}\"");
        return html;
    }

    /// <summary>What the salon's own switches do: the service is retired, or Anna can no longer be booked.</summary>
    private async Task SwitchOffAsync(bool service)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var changed = service
            ? await db.Services.Where(s => s.Id == _serviceId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false))
            : await db.StaffMembers.Where(s => s.Id == _annaId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        changed.ShouldBe(1);
    }

    /// <summary>A host where the salon can act between the check of the visit and the booking; its texts reach the shared recorder.</summary>
    private WebApplicationFactory<Program> HostWith(AfterSummaryBehavior meanwhile)
        => factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPipelineBehavior<BookingSummaryQuery, BookingSummary?>>(meanwhile);
            services.AddSingleton(factory.Sms);
        }));
}