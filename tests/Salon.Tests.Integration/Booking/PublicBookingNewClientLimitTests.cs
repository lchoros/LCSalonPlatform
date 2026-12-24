using System.Net;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// A new client holds at most two upcoming visits booked online until the first has been (ADR 0149): an email address
/// costs nothing, so this stops one person filling the diary. The desk is never restricted.
/// </summary>
public partial class PublicBookingTests
{
    private const string TooManySentence = "Once you have been for your first one you can book more online.";

    [Fact]
    public async Task A_new_client_s_third_upcoming_visit_is_refused_and_no_other_time_is_offered()
    {
        using var client = factory.ClientFor(HostA);
        await BookThroughTheFlowAsync(client, At(9, 0), _annaId);
        await BookThroughTheFlowAsync(client, At(10, 0), _annaId);

        // A browser that is not signed in, so the code comes first and the refusal after it.
        using var elsewhere = factory.ClientFor(HostA);
        var refused = await PostCodeAsync(elsewhere, await StartAsync(elsewhere, Fields(At(11, 0), _annaId)), factory.Sms.LastCodeFor(PhoneE164)!);

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
        html.ShouldContain(TooManySentence);
        html.ShouldNotContain("data-testid=\"start-again\"");
        (await AppointmentsAsync(_studio.Id)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_cancelled_visit_does_not_count()
    {
        using var client = factory.ClientFor(HostA);
        await BookThroughTheFlowAsync(client, At(9, 0), _annaId);
        var (second, _) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IBookingService>().CancelAsync(second.Id, byClient: true, reason: null);
        }

        using var elsewhere = factory.ClientFor(HostA);
        var booked = await PostCodeAsync(elsewhere, await StartAsync(elsewhere, Fields(At(11, 0), _annaId)), factory.Sms.LastCodeFor(PhoneE164)!);

        booked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Theory]
    [InlineData(AppointmentStatus.Completed, true)]
    [InlineData(AppointmentStatus.Booked, true)]
    [InlineData(AppointmentStatus.NoShow, false)]
    public async Task The_limit_ends_with_the_first_visit_that_has_been(AppointmentStatus past, bool mayBookMore)
    {
        using var client = factory.ClientFor(HostA);
        await BookThroughTheFlowAsync(client, At(9, 0), _annaId);
        await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        await PastVisitAsync(past);

        using var elsewhere = factory.ClientFor(HostA);
        var response = await PostCodeAsync(elsewhere, await StartAsync(elsewhere, Fields(At(11, 0), _annaId)), factory.Sms.LastCodeFor(PhoneE164)!);

        response.StatusCode.ShouldBe(mayBookMore ? HttpStatusCode.Redirect : HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_limit_is_the_salon_s_own_and_0_switches_it_off()
    {
        await SaveSettingsAsync(_studio.Id, s => { s.NewClientMaxUpcoming = 0; s.RequireSmsVerification = false; });
        using var client = factory.ClientFor(HostA);

        foreach (var hour in new[] { 9, 10, 11 })
        {
            (await PostDetailsAsync(client, Fields(At(hour, 0), _annaId))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }
    }

    [Fact]
    public async Task Without_a_code_the_details_step_says_it_itself()
    {
        await SaveSettingsAsync(_studio.Id, s => { s.NewClientMaxUpcoming = 1; s.RequireSmsVerification = false; });
        using var client = factory.ClientFor(HostA);
        (await PostDetailsAsync(client, Fields(At(9, 0), _annaId))).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var refused = await PostDetailsAsync(client, Fields(At(10, 0), _annaId));

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
        html.ShouldContain(TooManySentence);
        html.ShouldNotContain("Please pick another");
        (await AppointmentsAsync(_studio.Id)).Count.ShouldBe(1);
    }

    /// <summary>A visit of yesterday on the card the flow made: written straight to the table, as nobody can book the past.</summary>
    private async Task PastVisitAsync(AppointmentStatus status)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var like = db.Appointments.First();
        db.Appointments.Add(new Appointment
        {
            ClientId = like.ClientId,
            StaffMemberId = like.StaffMemberId,
            ServiceId = like.ServiceId,
            Start = like.Start - Duration.FromDays(2),
            End = like.End - Duration.FromDays(2),
            Status = status,
            Source = AppointmentSource.Admin,
            Currency = like.Currency,
        });
        await db.SaveChangesAsync();
    }
}