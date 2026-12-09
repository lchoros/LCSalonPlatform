using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.ClientPortal;

/// <summary>
/// A personal link to "My bookings" on a 390 px phone (ADR 0113): a client who has been before books again, the
/// confirmation email (read from the recording sender) carries their link, and opening it on another device shows the
/// visit ahead and the one before, with no code and no password. Asking for the link again, and a link that no
/// longer works, are captured too. Every screen passes axe and does not scroll sideways.
/// </summary>
public partial class PersonalLinkE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    [Fact]
    public async Task A_client_books_and_the_link_in_the_confirmation_email_opens_their_visits_ahead_and_behind()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        // A number and an address no earlier run can have left behind: a number gets three codes an hour.
        var digits = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var phoneE164 = "+447700" + digits;
        var email = $"wren{digits}@example.test";
        // The card exists because of a visit two weeks ago, which was done.
        var (pastVisit, _, _) = await app.AddVisitAsync(tenantId, "Wren", "Link" + digits, -Duration.FromDays(14), deposit: 0m, email: email, phoneE164: phoneE164);
        await app.SetVisitStatusAsync(tenantId, pastVisit, AppointmentStatus.Completed);

        try
        {
            // 1. The booking, as on any phone: service, anyone, a time, the details, the code.
            await using (var booking = await PhoneAsync())
            {
                var page = await booking.NewPageAsync();
                (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
                await page.GetByTestId("book-service").First.TapAsync();
                await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
                await page.ChooseAnyoneAsync();
                await page.GetByTestId("slot").First.TapAsync();
                // The tap only selects; Continue comes up once the page has settled.
                await page.SettleBookingAsync();
                await Assertions.Expect(page.GetByTestId("continue")).ToBeVisibleAsync();
                await page.GetByTestId("continue").TapAsync();
                await page.ReachAsync("**/details?*");
                await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Wren");
                await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Link" + digits);
                await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + digits);
                await page.GetByLabel("Email (optional)", new PageGetByLabelOptions { Exact = true }).FillAsync(email);
                await page.GetByTestId("submit-details").TapAsync();
                await page.ReachAsync("**/book/verify/*");
                await page.GetByTestId("code").FillAsync(app.Sms.LastCodeFor(phoneE164).ShouldNotBeNull());
                await page.GetByTestId("submit-code").TapAsync();
                await page.ReachAsync("**/book/done/*");
            }

            // 2. The confirmation email, as the client's inbox has it, carries the personal link.
            await app.DispatchEventsAsync();
            var confirmation = app.Emails.Messages.Last(m => m.To == email);
            var link = LinkPattern().Match(confirmation.TextBody.ShouldNotBeNull());
            link.Success.ShouldBeTrue(confirmation.TextBody);
            confirmation.TextBody.ShouldContain("All your bookings with us: ");

            // 3. Opened on another device: straight to the list, the secret gone from the address bar.
            await using var other = await PhoneAsync();
            var visits = await other.NewPageAsync();
            await visits.GotoAsync(app.TenantUrl(Slug) + new Uri(link.Value).AbsolutePath);
            await visits.ReachAsync(url => new Uri(url).AbsolutePath == "/my-bookings");
            visits.Url.ShouldNotContain(link.Value[(link.Value.LastIndexOf('/') + 1)..], Case.Sensitive);
            await Assertions.Expect(visits.GetByTestId("portal-visit")).ToHaveCountAsync(1);
            await Assertions.Expect(visits.GetByTestId("portal-past-visit")).ToHaveCountAsync(1);
            (await visits.GetByTestId("portal-past-state").TextContentAsync()).ShouldBe("Done");
            (await visits.GetByTestId("portal-past-book-again").GetAttributeAsync("href")).ShouldNotBeNull().ShouldEndWith("/staff");
            (await visits.ContentAsync()).ShouldNotContain("Link" + digits, Case.Sensitive, "the page names nobody");
            await CaptureAsync(visits, "portal-link-visits-mobile-390.png");

            // 4. Asking for the link again: one answer for everybody.
            await using var asking = await PhoneAsync();
            var ask = await asking.NewPageAsync();
            await ask.GotoAsync(app.TenantUrl(Slug) + "/my-bookings");
            await ask.ReachAsync("**/my-bookings/link");
            await ask.GetByLabel("Email address or mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync(email);
            await CaptureAsync(ask, "portal-link-request-mobile-390.png");
            await ask.GetByTestId("portal-send-link").TapAsync();
            await Assertions.Expect(ask.GetByTestId("portal-flash")).ToContainTextAsync("If we know you, we have sent your link");
            await CaptureAsync(ask, "portal-link-sent-mobile-390.png");

            // 5. A link that no longer works says so plainly and offers the way to a new one.
            await ask.GotoAsync(app.TenantUrl(Slug) + "/my-bookings/link/" + new string('A', 43));
            await Assertions.Expect(ask.GetByTestId("link-not-valid")).ToBeVisibleAsync();
            await CaptureAsync(ask, "portal-link-not-valid-mobile-390.png");
        }
        finally
        {
            // Other classes replace this salon's services and staff; the visits must not hold a foreign key on them.
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private Task<IBrowserContext> PhoneAsync()
        => app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
            IsMobile = true,
            HasTouch = true,
        });

    /// <summary>Once nothing is fading in: full-page screenshot, no sideways scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string fileName)
    {
        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(fileName + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    [GeneratedRegex(@"https?://[^\s""<]+/my-bookings/link/[A-Za-z0-9_-]{43}")]
    private static partial Regex LinkPattern();
}