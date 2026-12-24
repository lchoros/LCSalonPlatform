using Microsoft.Extensions.DependencyInjection;
using Salon.Services.Locations;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// Where to find the salon (ADR 0027): once the salon has entered its address, About us shows it with a maps link and
/// the phone number (ADR 0139), the confirmation, change and cancel pages carry it, and the emails end with it. Without an address nothing is shown and the
/// messages are what they were. Another salon's address never appears.
/// </summary>
public partial class PublicBookingTests
{
    private const string MapHref = "href=\"https://www.google.com/maps/search/?api=1&query=12%20High%20Street%2C%20London%20N1%209GU\"";

    [Fact]
    public async Task Without_an_address_the_booking_pages_show_no_contact_block()
    {
        using var client = factory.ClientFor(HostA);

        (await GetAsync(client, "/book")).ShouldNotContain("data-testid=\"salon-contact\"");
        (await GetAsync(client, DetailsPath(At(10, 0), _annaId))).ShouldNotContain("data-testid=\"salon-contact\"");
    }

    [Fact]
    public async Task With_an_address_about_us_says_where_to_find_the_salon_and_the_booking_steps_stay_free_of_it()
    {
        await SaveLocationAsync(_studio.Id, new LocationDetails(null, "12 High Street", null, "London", "N1 9GU", "020 7946 0020", "hello@studio20.example"));
        // The other salon's address must never show up on this salon's pages.
        await SaveLocationAsync(_polish.Id, new LocationDetails(null, "ul. Piękna 12", null, "Warszawa", "00-549", "22 123 45 67", null));
        using var client = factory.ClientFor(HostA);

        // Inside a booking the page is only the booking (ADR 0094), and the salon's address opens on that list (ADR 0139):
        // where to find the salon is on About us, the confirmation and the emails, not under every step.
        foreach (var path in new[] { "/book", $"/book/{_serviceId}", DetailsPath(At(10, 0), _annaId) })
        {
            var page = await GetAsync(client, path);
            page.ShouldNotContain("Where to find us", Case.Sensitive, path);
            page.ShouldNotContain("data-testid=\"salon-contact\"", Case.Sensitive, path);
            page.ShouldNotContain("Piękna", Case.Sensitive, path);
        }

        var about = await GetAsync(client, "/about");
        about.ShouldContain("data-testid=\"about-address\">12 High Street, London N1 9GU<");
        about.ShouldContain(MapHref);
        about.ShouldContain("href=\"tel:02079460020\"");
        about.ShouldContain("Call 020 7946 0020");
        about.ShouldContain("href=\"mailto:hello@studio20.example\"");
        about.ShouldNotContain("Piękna");

        var (appointment, donePath) = await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        var done = await GetAsync(client, donePath);
        done.ShouldContain("data-testid=\"salon-contact-address\">12 High Street, London N1 9GU<");
        done.ShouldContain(MapHref);
        (await GetAsync(client, $"/book/cancel/{appointment.PublicToken}")).ShouldContain("href=\"tel:02079460020\"");
        (await GetAsync(client, $"/book/change/{appointment.PublicToken}")).ShouldContain("href=\"tel:02079460020\"");
    }

    [Fact]
    public async Task The_polish_salon_shows_its_own_address_in_polish()
    {
        await SaveLocationAsync(_polish.Id, new LocationDetails("Salon PL Centrum", "ul. Piękna 12", null, "Warszawa", "00-549", "22 123 45 67", null));
        using var client = factory.ClientFor(HostB);

        var page = await GetAsync(client, "/about");

        page.ShouldContain("Kontakt");
        page.ShouldContain("Salon PL Centrum");
        page.ShouldContain("data-testid=\"about-address\">ul. Piękna 12, 00-549 Warszawa<");
        page.ShouldContain("Otwórz w mapach");
        page.ShouldContain("Zadzwoń: 22 123 45 67");
        page.ShouldNotContain("data-testid=\"about-email\"");
    }

    [Fact]
    public async Task The_confirmation_email_ends_with_the_address_and_the_text_stays_as_short_as_it_was()
    {
        await SaveNotificationSettingsAsync(s => s.TextConfirmations = true);
        await SaveLocationAsync(_studio.Id, new LocationDetails(null, "12 High Street", null, "London", "N1 9GU", "020 7946 0020", null));
        using var client = factory.ClientFor(HostA);
        await BookThroughTheFlowAsync(client, At(10, 0), _annaId);
        await DispatchAsync();

        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        email.TextBody.ShouldNotBeNull().ShouldEndWith("See you soon.\n\nStudio 20\n12 High Street, London N1 9GU\n020 7946 0020");
        email.HtmlBody.ShouldEndWith("<br>\n<br>\nStudio 20<br>\n12 High Street, London N1 9GU<br>\n020 7946 0020</p>");
        var text = ConfirmationTexts().ShouldHaveSingleItem();
        text.Body.ShouldNotContain("High Street");
    }

    private async Task SaveLocationAsync(Guid tenantId, LocationDetails details)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await scope.ServiceProvider.GetRequiredService<ILocationService>().SaveMainAsync(details);
    }
}