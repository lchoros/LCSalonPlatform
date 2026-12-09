using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Formatting;
using Salon.Services.Settings;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// Letting a kept time go from the calendar itself (ADR 0126): the kept block opens its own card, as a visit's block
/// does; the card asks first (the no-script confirm) and the "Yes" posts through the calendar's slice; the desk comes
/// back to the same view of the calendar, which no longer shows the block, and the time can be booked again. Another
/// salon's offer is not found, a login without the calendar is refused, and nothing is let go without the form's token.
/// Anna works 09:00 to 17:00 every day; a cut takes 30 minutes; the visit is three days ahead.
/// </summary>
[Collection(SharedDatabase.Name)]
public class CalendarReleaseKeptTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly LocalDate Day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(3);

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _anna;
    private Guid _cut;
    private Guid _olivia;
    private Guid _noah;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Sms.Clear();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var anna = new StaffMember { DisplayName = "Anna", SortOrder = 1, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
            db.StaffMembers.Add(anna);
            foreach (var day in WorkingHoursRules.Week)
            {
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            }

            var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP", SortOrder = 1 };
            db.Services.Add(cut);
            await db.SaveChangesAsync();
            (_anna, _cut) = (anna.Id, cut.Id);
        }

        _olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123");
        _noah = await VisitSeed.ClientAsync(factory, _studio.Id, "Noah", "Adams", "+447700900111");
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
            var booking = await settings.LoadAsync<BookingSettings>();
            booking.TellWaitlistWhenFreed = true;
            await settings.SaveAsync(booking);

            // No quiet hours, so the tests do not depend on the hour they run at.
            var notifications = await settings.LoadAsync<NotificationSettings>();
            (notifications.QuietHoursStartMinute, notifications.QuietHoursEndMinute) = (0, 0);
            await settings.SaveAsync(notifications);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_desk_lets_a_kept_time_go_from_the_calendar_after_saying_yes_and_comes_back_to_the_same_view()
    {
        var offer = await KeptAsync();
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        var weekPath = $"/admin/appointments/calendar?view=week&date={Day.ToIso()}&staff={_anna}";
        var cardPath = $"/admin/appointments/calendar/kept/{offer}?view=week&date={Day.ToIso()}&staff={_anna}";
        var releasePath = $"/admin/appointments/calendar/kept/{offer}/release";

        // The block on the grid and the row of the phone's list both open the kept time's own card, with the view kept.
        var week = await GetAsync(desk, weekPath);
        week.ShouldContain($"href=\"{cardPath}\"");
        var allDay = await GetAsync(desk, $"/admin/appointments/calendar?view=day&date={Day.ToIso()}");
        allDay.Split($"href=\"/admin/appointments/calendar/kept/{offer}?view=day&date={Day.ToIso()}\"").Length.ShouldBe(3, "the block on the grid and the row of the phone's list");

        // The card says for whom and until when, and its button only opens the question; the "Yes" is the form.
        var card = await GetAsync(desk, cardPath);
        card.ShouldContain("Kept for Noah Adams from the waitlist (Cut) until ");
        card.ShouldContain($"href=\"{weekPath}\" data-testid=\"back\"");
        card.ShouldContain($"href=\"/admin/appointments?date={Day.ToIso()}\" data-testid=\"kept-day-list\"");
        card.ShouldContain("<details class=\"confirm\" data-testid=\"confirm-release-kept\">");
        card.ShouldContain(">Let this time go<span class=\"sr-only\">: Noah Adams</span></summary>");
        card.ShouldContain($"<form method=\"post\" action=\"{releasePath}\" class=\"confirm-panel\" data-testid=\"release-kept-form\">");
        card.ShouldContain("<p>Let this time go? It is no longer kept for Noah Adams: anybody can book it, here or online.</p>");
        card.ShouldContain("name=\"view\" value=\"week\"");
        card.ShouldContain($"name=\"date\" value=\"{Day.ToIso()}\"");
        card.ShouldContain($"name=\"staff\" value=\"{_anna}\"");
        card.ShouldContain(">Yes, let it go</button>");
        (await OffersAsync()).ShouldHaveSingleItem().EndedAt.ShouldBeNull("opening the card lets nothing go");

        // Without the form's token nothing is let go.
        (await desk.PostAsync(new Uri(releasePath, UriKind.Relative), new FormUrlEncodedContent([new("view", "week")]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await OffersAsync()).ShouldHaveSingleItem().EndedAt.ShouldBeNull();

        // Yes: back to the same week of the same person, without the block, and the time can be booked again.
        var released = await PostAsync(desk, releasePath, card, ("view", "week"), ("date", Day.ToIso()), ("staff", _anna.ToString()));
        released.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        released.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(weekPath);
        week = await GetAsync(desk, weekPath);
        week.ShouldContain("The time is no longer kept. Anybody can book it now.");
        week.ShouldNotContain("data-testid=\"calendar-kept\"");
        var ended = (await OffersAsync()).ShouldHaveSingleItem();
        ended.Outcome.ShouldBe(WaitlistOfferEnd.Released);
        ended.EndedByUserId.ShouldNotBeNull();
        (await SlotsAsync()).ShouldContain(At(11, 0));

        // The card of a time no longer kept, and a second "Yes", find nothing.
        (await desk.GetAsync(new Uri(cardPath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync(desk, releasePath, card, ("view", "week"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_day_of_all_people_comes_back_as_it_was_and_an_address_that_is_not_a_view_goes_to_today()
    {
        var offer = await KeptAsync();
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var card = await GetAsync(owner, $"/admin/appointments/calendar/kept/{offer}?view=day&date={Day.ToIso()}");
        card.ShouldContain($"href=\"/admin/appointments/calendar?view=day&date={Day.ToIso()}\" data-testid=\"back\"");
        card.ShouldContain("name=\"view\" value=\"day\"");
        card.ShouldNotContain("name=\"staff\"", Case.Sensitive, "no person was chosen");

        var released = await PostAsync(owner, $"/admin/appointments/calendar/kept/{offer}/release", card, ("view", "day"), ("date", "//evil.example/admin"), ("staff", "not-a-person"));

        released.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        released.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/admin/appointments/calendar?view=day", "only a real day and person are put in the address");
        (await OffersAsync()).ShouldHaveSingleItem().Outcome.ShouldBe(WaitlistOfferEnd.Released);
    }

    [Fact]
    public async Task Another_salons_offer_is_not_found_and_a_login_without_the_calendar_is_refused()
    {
        var offer = await KeptAsync();
        var cardPath = $"/admin/appointments/calendar/kept/{offer}?view=day&date={Day.ToIso()}";
        var releasePath = $"/admin/appointments/calendar/kept/{offer}/release";

        using var theirOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        (await theirOwner.GetAsync(new Uri(cardPath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var theirCalendar = await GetAsync(theirOwner, $"/admin/appointments/calendar?view=day&date={Day.ToIso()}");
        (await PostAsync(theirOwner, releasePath, theirCalendar, ("view", "day"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Staff book visits but do not see clients' names: the calendar and its kept times are not theirs.
        using var staff = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Staff);
        var denied = await staff.GetAsync(new Uri(cardPath, UriKind.Relative));
        denied.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        denied.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        var refused = await PostAsync(staff, releasePath, await GetAsync(staff, "/admin/products"), ("view", "day"));
        refused.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        refused.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");

        (await OffersAsync()).ShouldHaveSingleItem().EndedAt.ShouldBeNull("nobody but the salon's desk lets its time go");
    }

    private static Instant At(int hour, int minute) => London.AtStrictly(Day + new LocalTime(hour, minute)).ToInstant();

    /// <summary>Noah waits for a cut; Olivia's visit with Anna at 11:00 is cancelled and the time is kept for him.</summary>
    private async Task<Guid> KeptAsync()
    {
        var added = await InScopeAsync(s => s.GetRequiredService<IWaitlistService>().AddAsync(new WaitlistRequest(_noah, _cut, null, null, null, null), null));
        added.ShouldBe(WaitlistAddOutcome.Added);
        var cancelled = await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _anna, _cut, At(11, 0), AppointmentStatus.CancelledByClient);
        (await InScopeAsync(s => s.GetRequiredService<IWaitlistOfferService>().OfferFreedTimeAsync(cancelled, SystemClock.Instance.GetCurrentInstant()))).ShouldBe(WaitlistOfferOutcome.Told);
        return (await OffersAsync()).ShouldHaveSingleItem().Id;
    }

    private async Task<IReadOnlyList<Instant>> SlotsAsync()
        => [.. (await InScopeAsync(s => s.GetRequiredService<IAvailabilityService>().GetSlotsAsync(_cut, _anna, Day, Day))).Select(s => s.Start)];

    private Task<List<WaitlistOffer>> OffersAsync()
        => InScopeAsync(s => s.GetRequiredService<SalonDbContext>().WaitlistOffers.AsNoTracking().ToListAsync());

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> act)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await act(scope.ServiceProvider);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string pageWithToken, params (string Key, string Value)[] fields)
        => client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(
            [new KeyValuePair<string, string>("__RequestVerificationToken", IdentityTestClient.AntiForgeryToken(pageWithToken)), .. fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value))]));

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }
}