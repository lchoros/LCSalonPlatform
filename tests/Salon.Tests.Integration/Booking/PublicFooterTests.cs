using Microsoft.Extensions.Configuration;
using Salon.Core.Identity;
using Salon.Services.Locations;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The salon's footer (ADR 0141), as clients know it from Versum: the salon's pages, their own way in, the privacy
/// notice, then the salon's name and address and the platform's name last. On the public pages only: inside a booking
/// and in the back office the footer stays the one line that keeps the privacy notice one tap away (ADR 0063).
/// </summary>
public partial class AboutPageTests
{
    [Fact]
    public async Task The_footer_links_the_salon_s_pages_and_gives_its_name_and_address()
    {
        await SaveLocationAsync(_studio.Id, new LocationDetails(null, "20 Drake Street", null, "Rochdale", "OL16 1NT", null, null));
        using var client = factory.ClientFor(HostA);

        foreach (var path in new[] { "/book", "/about", "/team", "/privacy" })
        {
            var footer = Footer(await GetAsync(client, path), path);

            footer.ShouldContain("<a href=\"/book\" class=\"footer-link\" data-testid=\"footer-services\">Services</a>", Case.Sensitive, path);
            footer.ShouldContain("<a href=\"/about\" class=\"footer-link\" data-testid=\"footer-about\">About us</a>", Case.Sensitive, path);
            footer.ShouldContain("<a href=\"/team\" class=\"footer-link\" data-testid=\"footer-team\">Staff</a>", Case.Sensitive, path);
            footer.ShouldContain("<a href=\"/my-bookings\" class=\"footer-link\" data-testid=\"footer-my-bookings\">My bookings</a>", Case.Sensitive, path);
            footer.ShouldContain("<a href=\"/privacy\" class=\"footer-link\" data-testid=\"footer-privacy\">How we use your details</a>", Case.Sensitive, path);
            footer.ShouldContain("data-testid=\"footer-salon-name\">Studio 20<", Case.Sensitive, path);
            footer.ShouldContain("data-testid=\"footer-address\">20 Drake Street, Rochdale OL16 1NT<", Case.Sensitive, path);
            footer.ShouldContain("data-testid=\"footer-brand\"", Case.Sensitive, path);
        }
    }

    [Fact]
    public async Task Without_an_address_the_footer_names_the_salon_only_and_speaks_its_language()
    {
        using var client = factory.ClientFor(HostB);

        var footer = Footer(await GetAsync(client, "/about"), "/about");

        footer.ShouldContain("data-testid=\"footer-salon-name\">Salon PL<");
        footer.ShouldNotContain("footer-address");
        footer.ShouldContain(">Usługi</a>");
        footer.ShouldContain(">O nas</a>");
        footer.ShouldContain(">Zespół</a>");
        footer.ShouldContain(">Moje wizyty</a>");
        footer.ShouldContain(">Jak używamy Twoich danych</a>");
    }

    [Fact]
    public async Task While_clients_cannot_sign_in_the_footer_has_no_my_bookings()
    {
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:ClientPortal"] = "false" })));
        using var client = ClientOf(host, HostA);

        var footer = Footer(await GetAsync(client, "/book"), "/book");

        footer.ShouldNotContain("footer-my-bookings");
        footer.ShouldContain("data-testid=\"footer-services\"");
    }

    [Fact]
    public async Task Inside_a_booking_in_the_back_office_and_on_the_platform_the_footer_is_the_one_line()
    {
        using var client = factory.ClientFor(HostA);

        // Inside a booking (ADR 0094) the page is only the booking: the time and staff steps carry no footer at all (the
        // owner, 2026-11-25), and the details step keeps the one line with the privacy notice (PublicBookingPrivacyTests).
        var time = await GetAsync(client, $"/book/{_serviceId}?staff=any");
        time.ShouldNotContain("data-testid=\"public-footer\"");
        time.ShouldNotContain("data-testid=\"footer-privacy\"");
        (await GetAsync(client, $"/book/{_serviceId}/staff")).ShouldNotContain("data-testid=\"public-footer\"");
        // The staff sign-in page belongs to the back office.
        (await GetAsync(client, "/account/login")).ShouldNotContain("data-testid=\"public-footer\"");
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await GetAsync(owner, "/admin/settings/salon-details")).ShouldNotContain("data-testid=\"public-footer\"");
        using var platform = factory.ClientFor("localhost");
        (await GetAsync(platform, "/")).ShouldNotContain("data-testid=\"public-footer\"");
    }

    /// <summary>The salon's footer, from its mark to its end.</summary>
    private static string Footer(string html, string path)
    {
        var start = html.IndexOf("data-testid=\"public-footer\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(-1, $"{path} has the salon's footer");
        return html[start..html.IndexOf("</footer>", start, StringComparison.Ordinal)];
    }
}