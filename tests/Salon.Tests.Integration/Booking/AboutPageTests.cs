using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Locations;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The salon's "About us" page and the public menu (ADR 0108): on the salon's address only, with what the owner wrote,
/// the facilities they ticked, how to reach the salon, the opening hours read off the rota of the people who take
/// bookings and whether it is open now in the salon's time. A block with nothing in it is left out; another salon's
/// words never show; the menu is on the public pages and not inside a booking or the back office.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class AboutPageTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _serviceId;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        _serviceId = await SeedTeamAsync(_studio.Id);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_page_is_on_the_salon_s_address_only()
    {
        using var platform = factory.ClientFor("localhost");

        (await platform.GetAsync(new Uri("/about", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Opening_hours_are_the_earliest_start_to_the_latest_end_of_the_people_who_take_bookings()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/about");

        html.ShouldContain("<h1 class=\"page-title\" data-testid=\"about-title\">Studio 20</h1>");
        // Tom weekdays 09:00–17:00, Anna Tuesday to Saturday 09:30–18:00. Zoe has left (inactive) and the owner takes no
        // bookings: both work on Sunday and neither opens it. Tom's week off changes nothing: the table is the usual week.
        HoursRows(html).ShouldBe(
        [
            ("Monday", "09:00 – 17:00"),
            ("Tuesday", "09:00 – 18:00"),
            ("Wednesday", "09:00 – 18:00"),
            ("Thursday", "09:00 – 18:00"),
            ("Friday", "09:00 – 18:00"),
            ("Saturday", "09:30 – 18:00"),
            ("Sunday", "Closed"),
        ]);
        html.ShouldContain("href=\"/book\" class=\"btn btn-primary w-full sm:w-auto\" data-testid=\"about-book\">Book an appointment</a>");
        html.ShouldContain("data-testid=\"about-status\"");
    }

    [Fact]
    public async Task Blocks_the_owner_has_not_filled_in_are_left_out()
    {
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/about");

        html.ShouldNotContain("data-testid=\"about-intro\"");
        html.ShouldNotContain("data-testid=\"about-amenities\"");
        html.ShouldNotContain("data-testid=\"about-contact\"");
        html.ShouldContain("data-testid=\"about-hours\"");
    }

    [Fact]
    public async Task A_salon_with_nobody_on_the_rota_says_nothing_about_hours()
    {
        using var client = factory.ClientFor(HostB);

        var html = await GetAsync(client, "/about");

        html.ShouldContain("data-testid=\"about-title\">Salon PL<");
        html.ShouldNotContain("data-testid=\"about-hours\"");
        html.ShouldNotContain("data-testid=\"about-status\"");
        html.ShouldContain("data-testid=\"about-book\"");
    }

    [Fact]
    public async Task What_the_owner_wrote_ticked_and_entered_is_on_the_page()
    {
        await SaveAboutAsync(_studio.Id, new AboutSettings
        {
            Intro = "A small salon near the station.\nWalk-ins welcome on Saturdays.",
            Amenities = Amenities.WiFi | Amenities.Parking,
            SocialLink = "https://www.facebook.com/studio20",
        });
        await SaveLocationAsync(_studio.Id, new LocationDetails(null, "12 High Street", null, "London", "N1 9GU", "020 7946 0020", "hello@studio20.example"));
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/about");

        html.ShouldContain("data-testid=\"about-intro\">A small salon near the station.\nWalk-ins welcome on Saturdays.</p>");
        AmenityNames(html).ShouldBe(["Parking", "Wi-Fi"]);
        html.ShouldContain("data-testid=\"about-address\">12 High Street, London N1 9GU<");
        html.ShouldContain("href=\"https://www.google.com/maps/search/?api=1&query=12%20High%20Street%2C%20London%20N1%209GU\"");
        html.ShouldContain("href=\"tel:02079460020\"");
        html.ShouldContain("Call 020 7946 0020");
        html.ShouldContain("href=\"mailto:hello@studio20.example\"");
        html.ShouldContain("href=\"https://www.facebook.com/studio20\" target=\"_blank\" rel=\"noopener noreferrer\" data-testid=\"about-social\"");
        html.ShouldContain(">facebook.com/studio20<");
    }

    [Fact]
    public async Task A_social_link_alone_still_makes_a_contact_block()
    {
        await SaveAboutAsync(_studio.Id, new AboutSettings { SocialLink = "https://instagram.com/studio20" });
        using var client = factory.ClientFor(HostA);

        var html = await GetAsync(client, "/about");

        html.ShouldContain("data-testid=\"about-contact\"");
        html.ShouldContain("data-testid=\"about-social\"");
        html.ShouldNotContain("data-testid=\"about-address\"");
    }

    [Fact]
    public async Task The_intro_is_shown_as_text_never_as_markup()
    {
        // The form refuses tags; a value that got in another way is still only text on the page.
        await SaveAboutAsync(_studio.Id, new AboutSettings { Intro = "<script>alert(1)</script>Hello" });
        using var client = factory.ClientFor(HostA);

        var response = await client.GetAsync(new Uri("/about", UriKind.Relative));
        var raw = await response.Content.ReadAsStringAsync();

        raw.ShouldNotContain("<script>alert(1)</script>");
        raw.ShouldContain("&lt;script&gt;alert(1)&lt;/script&gt;Hello");
    }

    [Fact]
    public async Task Each_salon_shows_only_its_own_words_and_the_polish_salon_speaks_polish()
    {
        await SaveAboutAsync(_studio.Id, new AboutSettings { Intro = "Studio intro", Amenities = Amenities.Parking });
        await SaveAboutAsync(_polish.Id, new AboutSettings { Intro = "Mały salon przy dworcu.", Amenities = Amenities.CardPayments | Amenities.StepFreeAccess });
        await SaveLocationAsync(_polish.Id, new LocationDetails(null, "ul. Piękna 12", null, "Warszawa", "00-549", "22 123 45 67", null));
        await SeedTeamAsync(_polish.Id);
        using var polish = factory.ClientFor(HostB);
        using var studio = factory.ClientFor(HostA);

        var pl = await GetAsync(polish, "/about");
        var en = await GetAsync(studio, "/about");

        pl.ShouldContain("O nas");
        pl.ShouldContain("Mały salon przy dworcu.");
        pl.ShouldNotContain("Studio intro");
        AmenityNames(pl).ShouldBe(["Płatność kartą", "Wejście bez schodów"]);
        pl.ShouldContain("data-testid=\"about-address\">ul. Piękna 12, 00-549 Warszawa<");
        HoursRows(pl)[0].ShouldBe(("Poniedziałek", "09:00 – 17:00"));
        HoursRows(pl)[6].ShouldBe(("Niedziela", "Zamknięte"));
        pl.ShouldContain("data-testid=\"about-book\">Zarezerwuj wizytę<");

        en.ShouldContain("Studio intro");
        en.ShouldNotContain("Mały salon");
        en.ShouldNotContain("Piękna");
        AmenityNames(en).ShouldBe(["Parking"]);
    }

    [Theory]
    // Tuesday 8 December 2026, noon in London (GMT): open until Anna leaves.
    [InlineData(2026, 12, 8, 12, 0, "Open now · closes 18:00", "is-open")]
    // Tuesday, a quarter to nine: Tom starts at nine.
    [InlineData(2026, 12, 8, 8, 45, "Closed now · opens at 09:00", "is-closed")]
    // Saturday at six: nobody works on Sunday, so Monday.
    [InlineData(2026, 12, 12, 18, 0, "Closed now · opens Mon 09:00", "is-closed")]
    // Sunday, ten minutes past midnight.
    [InlineData(2026, 12, 13, 0, 10, "Closed now · opens Mon 09:00", "is-closed")]
    // Summer time: 08:30 UTC on Saturday 13 June 2026 is 09:30 in London, the minute Anna starts.
    [InlineData(2026, 6, 13, 8, 30, "Open now · closes 18:00", "is-open", true)]
    public async Task Open_or_closed_now_is_worked_out_in_the_salon_s_time(int year, int month, int day, int hour, int minute, string status, string state, bool utc = false)
    {
        var moment = utc
            ? Instant.FromUtc(year, month, day, hour, minute)
            : new LocalDateTime(year, month, day, hour, minute).InZoneStrictly(London).ToInstant();
        using var host = WithClock(moment);
        using var client = ClientOf(host, HostA);

        var html = await GetAsync(client, "/about");

        html.ShouldContain($"data-testid=\"about-status\">{status}<");
        html.ShouldContain($"class=\"about-status {state}\"");
        TodayRow(html).ShouldBe(moment.InZone(London).DayOfWeek.ToString());
    }

    [Fact]
    public async Task The_public_menu_is_on_the_public_pages_and_marks_the_page_you_are_on()
    {
        using var client = factory.ClientFor(HostA);

        var about = await GetAsync(client, "/about");
        var book = await GetAsync(client, "/book");

        about.ShouldContain("data-testid=\"public-menu\"");
        about.ShouldContain("<a href=\"/about\" class=\"public-menu-link\" data-testid=\"public-menu-about\" aria-current=\"page\">About us</a>");
        about.ShouldContain("<a href=\"/book\" class=\"public-menu-link\" data-testid=\"public-menu-services\">Services</a>");
        book.ShouldContain("<a href=\"/book\" class=\"public-menu-link\" data-testid=\"public-menu-services\" aria-current=\"page\">Services</a>");
        // The salon's address itself opens on Services (ADR 0139).
        var home = await client.GetAsync(new Uri("/", UriKind.Relative));
        home.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/book");
    }

    [Fact]
    public async Task The_menu_stays_out_of_a_booking_the_back_office_and_the_platform()
    {
        using var client = factory.ClientFor(HostA);

        // Inside a booking (ADR 0094) the page is only the booking: the staff step and the time page.
        (await GetAsync(client, $"/book/{_serviceId}/staff")).ShouldNotContain("data-testid=\"public-menu\"");
        (await GetAsync(client, $"/book/{_serviceId}?staff=any")).ShouldNotContain("data-testid=\"public-menu\"");
        // The staff sign-in page belongs to the back office.
        (await GetAsync(client, "/account/login")).ShouldNotContain("data-testid=\"public-menu\"");
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await GetAsync(owner, "/admin/settings/salon-details")).ShouldNotContain("data-testid=\"public-menu\"");
        using var platform = factory.ClientFor("localhost");
        (await GetAsync(platform, "/")).ShouldNotContain("data-testid=\"public-menu\"");
    }

    [Fact]
    public async Task The_polish_menu_speaks_polish()
    {
        using var client = factory.ClientFor(HostB);

        var html = await GetAsync(client, "/about");

        html.ShouldContain("data-testid=\"public-menu-services\"");
        html.ShouldContain(">Usługi</a>");
        html.ShouldContain(">O nas</a>");
    }

    /// <summary>
    /// Tom weekdays 09:00–17:00 (and a week off starting today), Anna Tuesday to Saturday 09:30–18:00, Zoe (inactive) and
    /// the owner (takes no bookings) on Sunday; one service.
    /// </summary>
    private async Task<Guid> SeedTeamAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var tom = new StaffMember { DisplayName = "Tom", SortOrder = 1, CreatedAt = now };
        var anna = new StaffMember { DisplayName = "Anna", SortOrder = 2, CreatedAt = now };
        var zoe = new StaffMember { DisplayName = "Zoe", SortOrder = 3, CreatedAt = now, IsActive = false };
        var owner = new StaffMember { DisplayName = "Owner", SortOrder = 4, CreatedAt = now, IsBookable = false };
        db.StaffMembers.AddRange(tom, anna, zoe, owner);
        foreach (var day in WorkingHoursRules.Week.Take(5))
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = tom.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
        }

        foreach (var day in WorkingHoursRules.Week.Skip(1).Take(5))
        {
            db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 30), End = new LocalTime(18, 0) });
        }

        db.WorkingHours.Add(new WorkingHours { StaffMemberId = zoe.Id, Day = IsoDayOfWeek.Sunday, Start = new LocalTime(10, 0), End = new LocalTime(16, 0) });
        db.WorkingHours.Add(new WorkingHours { StaffMemberId = owner.Id, Day = IsoDayOfWeek.Sunday, Start = new LocalTime(8, 0), End = new LocalTime(20, 0) });
        var today = now.InZone(London).Date;
        db.StaffTimeOff.Add(new StaffTimeOff { StaffMemberId = tom.Id, FromDate = today, ToDate = today.PlusDays(7), CreatedAt = now });
        var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = tenantId == _polish.Id ? "PLN" : "GBP", SortOrder = 1 };
        db.Services.Add(cut);
        await db.SaveChangesAsync();
        return cut.Id;
    }

    private async Task SaveAboutAsync(Guid tenantId, AboutSettings settings)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await scope.ServiceProvider.GetRequiredService<ISettingService>().SaveAsync(settings);
    }

    private async Task SaveLocationAsync(Guid tenantId, LocationDetails details)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await scope.ServiceProvider.GetRequiredService<ILocationService>().SaveMainAsync(details);
    }

    private WebApplicationFactory<Program> WithClock(Instant now)
        => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(new FixedClock(now));
        }));

    private static HttpClient ClientOf(WebApplicationFactory<Program> host, string hostName)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<(string Day, string Hours)> HoursRows(string html)
        => [.. HoursRowPattern().Matches(html).Select(m => (m.Groups["day"].Value, m.Groups["hours"].Value))];

    private static List<string> AmenityNames(string html)
        => [.. AmenityPattern().Matches(html).Select(m => m.Groups["name"].Value)];

    private static string TodayRow(string html) => TodayPattern().Match(html).Groups["day"].Value;

    [GeneratedRegex("<tr data-testid=\"about-hours-day\"[^>]*>\\s*<th scope=\"row\"[^>]*>(?<day>[^<]+)</th>\\s*<td[^>]*>(?<hours>[^<]+)</td>")]
    private static partial Regex HoursRowPattern();

    [GeneratedRegex("data-testid=\"about-amenity\">[\\s\\S]*?<span>(?<name>[^<]+)</span>")]
    private static partial Regex AmenityPattern();

    [GeneratedRegex("<tr data-testid=\"about-hours-day\" data-day=\"(?<day>[A-Za-z]+)\" aria-current=\"date\"")]
    private static partial Regex TodayPattern();

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}