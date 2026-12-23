using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Clients;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// The day list (the desk) and My day (the person) say when a visit's processing gap is (ADR 0135), so reception sees
/// the time it can fill and the stylist sees when they are free; a visit without a gap says nothing more. Anna works
/// 09:00–17:00; "Colour" is 180 minutes with 60 of processing after the first 60; a cut sits in the gap.
/// </summary>
[Collection(SharedDatabase.Name)]
public class GapOnTheListsTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "gap-lists.localhost";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _tenant = null!;
    private Guid _annaId;
    private LocalDate _day;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-lists");
        _day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(1);
        await SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_day_list_shows_the_colour_s_processing_time_and_nothing_for_the_cut()
    {
        using var owner = await factory.SignedInClientAsync(Host, _tenant.Id, Role.Owner);

        var html = await GetAsync(owner, $"/admin/appointments?date={Iso(_day)}");

        (html.Split("data-testid=\"appointment-gap\"").Length - 1).ShouldBe(1, "only the colour has a gap");
        html.ShouldContain("Processing 11:00–12:00: free for another client");
    }

    [Fact]
    public async Task My_day_tells_the_person_when_they_are_free()
    {
        await factory.CreateUserAsync(_tenant.Id, "anna@gap-lists.test", Role.Staff);
        await using (var scope = factory.CreateTenantScope(_tenant.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var userId = await db.Users.Where(u => u.Email == "anna@gap-lists.test").Select(u => u.Id).SingleAsync();
            await db.StaffMembers.Where(s => s.Id == _annaId).ExecuteUpdateAsync(s => s.SetProperty(m => m.UserId, userId));
        }

        using var anna = factory.ClientFor(Host);
        (await IdentityTestClient.LoginAsync(anna, "anna@gap-lists.test", IdentityTestClient.Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var html = await GetAsync(anna, $"/admin/my-day?date={Iso(_day)}");

        (html.Split("data-testid=\"my-visit-gap\"").Length - 1).ShouldBe(1);
        html.ShouldContain("Processing 11:00–12:00, you're free");
    }

    private static string Iso(LocalDate day) => LocalDatePattern.Iso.Format(day);

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private async Task SeedAsync()
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var anna = new StaffMember { DisplayName = "Anna", Colour = "#BE185D", SortOrder = 1, CreatedAt = now };
        db.StaffMembers.Add(anna);
        foreach (var weekday in WorkingHoursRules.Week)
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = weekday, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(60), Price = 30m, Currency = "GBP" };
        db.Services.AddRange(colour, cut);
        var olivia = new Client { FirstName = "Olivia", LastName = "Brown", Phone = "+447700900123", CreatedAt = now, UpdatedAt = now };
        var maya = new Client { FirstName = "Maya", LastName = "Green", Phone = "+447700900124", CreatedAt = now, UpdatedAt = now };
        db.Clients.AddRange(olivia, maya);
        await db.SaveChangesAsync();
        _annaId = anna.Id;

        var booking = scope.ServiceProvider.GetRequiredService<IBookingService>();
        await booking.BookAsync(new BookAppointmentRequest(olivia.Id, anna.Id, colour.Id, At(10, 0), AppointmentSource.Admin));
        await booking.BookAsync(new BookAppointmentRequest(maya.Id, anna.Id, cut.Id, At(11, 0), AppointmentSource.Admin));
    }

    private Instant At(int hour, int minute) => London.AtLeniently(_day.At(new LocalTime(hour, minute))).ToInstant();
}