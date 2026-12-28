using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Booking;
using Salon.Services.Catalog;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// ADR 0167: a visit outlives what was switched off since. The desk moves a visit of a retired service, measured by the
/// visit itself, and moves a visit away from a person who takes no more bookings; nothing new is booked for either.
/// </summary>
public partial class CalendarTests
{
    [Fact]
    public async Task A_visit_of_a_retired_service_is_moved_with_the_form_and_by_a_drop()
    {
        var appointment = await BookAsync(_annaId, At(10, 0));
        await RetireServiceAsync(_serviceId);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        (await GetAsync(client, $"{CalendarPath}/{appointment.Id}")).ShouldContain(Offered(At(11, 0)));
        var moved = await PostMoveAsync(client, appointment.Id, _annaId, At(11, 0));

        moved.StatusCode.ShouldBe(HttpStatusCode.Redirect, await moved.Content.ReadAsStringAsync());
        (await StartAsync(appointment.Id)).ShouldBe(At(11, 0));

        var dropped = await PostDropAsync(client, appointment.Id, _tomId, Iso(_day), 12 * 60);

        dropped.StatusCode.ShouldBe(HttpStatusCode.NoContent, await dropped.Content.ReadAsStringAsync());
        (await StartAsync(appointment.Id)).ShouldBe(At(12, 0));
    }

    [Fact]
    public async Task The_times_for_a_visit_of_a_retired_service_fit_its_own_length_and_gap()
    {
        // 60 minutes of work, 60 of processing, 60 of work; stretched on the visit to 75 of processing.
        var colourId = await AddColourAsync();
        var colour = await BookAsync(_annaId, At(9, 0), colourId);
        await InTenantAsync(_studio.Id, sp => sp.GetRequiredService<IBookingService>().ChangeGapAsync(colour.Id, 75));
        await BookAsync(_annaId, At(14, 0));
        await RetireServiceAsync(colourId);
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var card = await GetAsync(client, $"{CalendarPath}/{colour.Id}");

        card.ShouldContain(Offered(At(10, 45)), Case.Sensitive, "ends at 14:00, when the next visit starts");
        card.ShouldNotContain(Offered(At(11, 0)), Case.Sensitive, "the service's own 180 minutes would fit, the visit's 195 do not");
        card.ShouldContain(Offered(At(13, 0)), Case.Sensitive, "the other visit falls inside this one's gap");

        (await PostMoveAsync(client, colour.Id, _annaId, At(13, 0))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var row = await InTenantAsync(_studio.Id, sp => sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().SingleAsync(a => a.Id == colour.Id));
        (row.Start, row.GapStart, row.GapEnd, row.End).ShouldBe((At(13, 0), (Instant?)At(14, 0), (Instant?)At(15, 15), At(16, 15)));
    }

    [Fact]
    public async Task Nothing_new_is_booked_for_a_retired_service_and_a_client_online_does_not_move_it()
    {
        var appointment = await BookAsync(_annaId, At(10, 0));
        await RetireServiceAsync(_serviceId);

        foreach (var source in new[] { AppointmentSource.Admin, AppointmentSource.Online })
        {
            await Should.ThrowAsync<NoLongerBookableException>(() => InTenantAsync(_studio.Id, sp => sp.GetRequiredService<IBookingService>().BookAsync(
                new BookAppointmentRequest(_clientId, _annaId, _serviceId, At(12, 0), source))));
        }

        await Should.ThrowAsync<NoLongerBookableException>(() => InTenantAsync(_studio.Id, sp => sp.GetRequiredService<IAvailabilityService>()
            .GetSlotsAsync(_serviceId, _annaId, _day, _day, GapAudience.Desk)));
        await Should.ThrowAsync<NoLongerBookableException>(() => InTenantAsync(_studio.Id, sp => sp.GetRequiredService<IBookingService>()
            .MoveAsync(appointment.Id, _annaId, At(12, 0), audience: GapAudience.Online)));
        (await StartAsync(appointment.Id)).ShouldBe(At(10, 0));
    }

    [Fact]
    public async Task A_visit_is_moved_away_from_a_person_who_takes_no_more_bookings_and_never_to_them()
    {
        var annas = await BookAsync(_annaId, At(10, 0));
        var toms = await BookAsync(_tomId, At(13, 0));
        await InTenantAsync(_studio.Id, sp => sp.GetRequiredService<SalonDbContext>().StaffMembers.Where(s => s.Id == _annaId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false).SetProperty(x => x.IsBookable, false)));
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        // The card still says whose visit it is; the move form names only people it can go to, with their times.
        var card = await GetAsync(client, $"{CalendarPath}/{annas.Id}");
        card.ShouldContain("Anna Kowalska");
        card.ShouldNotContain($"<option value=\"{_annaId}\"");
        card.ShouldContain($"<option value=\"{_tomId}\" selected");
        card.ShouldContain(Offered(At(10, 0)), Case.Sensitive, "Tom is free when the visit is now");

        var refused = await PostMoveAsync(client, toms.Id, _annaId, At(11, 0));
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("This staff member can no longer be booked. Choose somebody else.");
        (await PostDropAsync(client, toms.Id, _annaId, Iso(_day), 11 * 60)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await PostDropAsync(client, annas.Id, _annaId, Iso(_day), 11 * 60)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await StartAsync(toms.Id)).ShouldBe(At(13, 0));
        (await StartAsync(annas.Id)).ShouldBe(At(10, 0));

        (await PostDropAsync(client, annas.Id, _tomId, Iso(_day), 10 * 60)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await InTenantAsync(_studio.Id, sp => sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().Where(a => a.Id == annas.Id).Select(a => a.StaffMemberId).SingleAsync())).ShouldBe(_tomId);
    }

    private static string Offered(Instant start) => $"start={Uri.EscapeDataString(InstantPattern.ExtendedIso.Format(start))}#move-confirm";

    private Task<Appointment> BookAsync(Guid staffId, Instant start, Guid serviceId)
        => InTenantAsync(_studio.Id, sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_clientId, staffId, serviceId, start, AppointmentSource.Admin)));

    private Task<int> RetireServiceAsync(Guid serviceId)
        => InTenantAsync(_studio.Id, sp => sp.GetRequiredService<SalonDbContext>().Services.Where(s => s.Id == serviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false)));

    private Task<Guid> AddColourAsync()
        => InTenantAsync(_studio.Id, async sp =>
        {
            var db = sp.GetRequiredService<SalonDbContext>();
            var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
            db.Services.Add(colour);
            await db.SaveChangesAsync();
            return colour.Id;
        });
}