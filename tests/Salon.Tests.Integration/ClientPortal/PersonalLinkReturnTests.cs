using Salon.Core.Messaging;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.ClientPortal;

/// <summary>
/// The way back a personal link may carry (ADR 0140): asked for from a booking, the link returns the client to that step
/// of the booking. The address is the visitor's to write, so only a step of this salon's booking flow is kept, when the
/// page shows it, when the link is made and again when it is opened; anything else goes to "My bookings" as before.
/// </summary>
public partial class PersonalLinkTests
{
    [Fact]
    public async Task A_way_back_outside_the_booking_is_dropped_and_the_link_goes_to_my_bookings()
    {
        foreach (var outside in new[] { "https://evil.example/book", "/admin", "/book/../admin" })
        {
            factory.Emails.Clear();
            using var browser = factory.ClientFor(HostA);
            var page = await GetAsync(browser, LinkPagePath + "?return=" + Uri.EscapeDataString(outside));
            page.ShouldNotContain("portal-back-to-booking", Case.Sensitive, outside);
            page.ShouldNotContain("evil.example", Case.Sensitive, outside);

            var response = await PostFormAsync(browser, LinkPagePath, page, ("EmailOrPhone", OliviaEmail), ("ReturnPath", outside));

            response.Headers.Location!.OriginalString.ShouldBe(LinkPagePath, outside);
            var body = factory.Emails.Messages.ShouldHaveSingleItem(outside).TextBody.ShouldNotBeNull();
            body.ShouldNotContain("return=", Case.Sensitive, outside);
            using var device = factory.ClientFor(HostA);
            (await device.GetAsync(new Uri(new Uri(LinkPattern().Match(body).Value).AbsolutePath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath, outside);
        }

        // A way back written onto a link by hand is held to the same rule.
        var url = await IssueAsync(_studio.Id, _olivia, MessageChannel.Email);
        using var other = factory.ClientFor(HostA);
        var opened = await other.GetAsync(new Uri(new Uri(url).AbsolutePath + "?return=" + Uri.EscapeDataString("https://evil.example/book"), UriKind.Relative));
        opened.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
    }

    [Fact]
    public async Task A_way_back_into_the_booking_is_kept_from_the_page_to_the_opened_link()
    {
        var step = $"/book/{_serviceId}/details?start=2026-12-24T11%3A30%3A00Z&staff={_staffId}";
        using var browser = factory.ClientFor(HostA);

        var page = await GetAsync(browser, LinkPagePath + "?return=" + Uri.EscapeDataString(step));
        page.ShouldContain($"name=\"ReturnPath\" value=\"{step}\"");
        page.ShouldContain($"href=\"{step}\" data-testid=\"portal-back-to-booking\"");
        var response = await PostFormAsync(browser, LinkPagePath, page, ("EmailOrPhone", OliviaEmail), ("ReturnPath", step));

        response.Headers.Location!.OriginalString.ShouldBe(LinkPagePath + "?return=" + Uri.EscapeDataString(step));
        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        var link = new Uri(LinkPattern().Match(email.TextBody.ShouldNotBeNull()).Value + "?return=" + Uri.EscapeDataString(step));
        email.TextBody.ShouldContain(link.OriginalString);
        email.HtmlBody.ShouldContain(link.OriginalString.Replace("&", "&amp;", StringComparison.Ordinal) + "\">", Case.Sensitive, "the link is clickable");
        using var device = factory.ClientFor(HostA);
        var opened = await device.GetAsync(new Uri(link.PathAndQuery, UriKind.Relative));
        opened.Headers.Location!.OriginalString.ShouldBe(step);
        SetCookies(opened, ClientCookie).ShouldNotBeEmpty();
    }
}
