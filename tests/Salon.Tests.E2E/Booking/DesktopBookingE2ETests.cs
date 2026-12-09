using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The booking on a 1280 px desk (ADR 0094, "The wide screen"): the time page in two columns — the days and times at
/// the left, the booking in a card at the right that stays in view, Continue inside it — who with in a dialog in the
/// middle of the page, the list of services beside a card of what the booking holds so far, and a visit of two
/// services booked to the end. Layout is asserted only where the stylesheet is loaded (CI serves pages without it);
/// the walk itself, the screenshots and the axe passes run everywhere.
/// </summary>
public class DesktopBookingE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 1280;
    private const int Height = 800;

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_client_books_two_services_on_a_desk_with_the_booking_in_a_card_beside_the_times()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        try
        {
            await BookAsync(Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            // Other classes replace this salon's services and staff; the booking must not hold a foreign key on them.
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private async Task BookAsync(string suffix)
    {
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = Height } });
        var page = await context.NewPageAsync();

        (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        var styled = await StylesheetLoadedAsync(page);

        // The list of services: the list at the left, the card of the booking at the right, saying nothing is chosen yet.
        await Assertions.Expect(page.GetByTestId("visit-so-far-empty")).ToHaveCountAsync(1);
        if (styled)
        {
            var side = await BoxAsync(page.GetByTestId("visit-so-far"));
            var list = await BoxAsync(page.GetByTestId("service-list"));
            side.X.ShouldBeGreaterThanOrEqualTo(list.X + list.Width, "the card is a column at the right of the list");
            side.Width.ShouldBeInRange(20 * 16, 25 * 16, "the card is narrow");
        }

        await CaptureAsync(page, "book-services-desktop-1280.png");
        await page.GetByTestId("book-service").First.ClickAsync();
        await page.ReachAsync("**/book/*/staff");

        // Who with has a step of its own (ADR 0104), one column on a desk too.
        (await page.GetByTestId("step").TextContentAsync()).ShouldBe("Step 2 of 4");
        await CaptureAsync(page, "book-staff-step-desktop-1280.png");

        // The time page as an address without an answer reaches it, so the question is still open there.
        await page.GotoAsync(PageNavigationExtensions.WithoutStaffStep(page.Url));
        await page.ReachAsync(url => !PageNavigationExtensions.IsStaffStep(url));

        // The time page: the booking is a card at the right of the times, with the total and Continue inside it, and
        // the way out at the top right of the page, above the card.
        if (styled)
        {
            var side = await BoxAsync(page.GetByTestId("booking-side"));
            var times = await BoxAsync(page.Locator(".vt-times"));
            side.X.ShouldBeGreaterThanOrEqualTo(times.X + times.Width, "the booking is a column at the right of the times");
            side.Width.ShouldBeInRange(20 * 16, 25 * 16, "the card is narrow");
            Inside(await BoxAsync(page.GetByTestId("continue-off")), side).ShouldBeTrue("Continue is inside the card");
            Inside(await BoxAsync(page.GetByTestId("summary-total")), side).ShouldBeTrue("the total is inside the card");
            Inside(await BoxAsync(page.GetByTestId("visit-line")), side).ShouldBeTrue("the service is inside the card");
            var close = await BoxAsync(page.GetByTestId("close-booking"));
            (close.X + close.Width).ShouldBeGreaterThan(side.X + side.Width - 2, "the cross is at the right edge of the page");
            (close.Y + close.Height).ShouldBeLessThanOrEqualTo(side.Y, "the cross is above the card");
        }

        // Continue tapped too early still says what is missing.
        await Assertions.Expect(page.GetByTestId("pick-first")).ToBeHiddenAsync();
        await page.GetByTestId("continue-off").ClickAsync();
        await Assertions.Expect(page.GetByTestId("pick-first")).ToBeVisibleAsync();

        // Who with: on a desk a dialog in the middle of a dimmed page, not the whole screen.
        await page.GetByTestId("change-staff").ClickAsync();
        await page.WaitForFunctionAsync("() => getComputedStyle(document.getElementById('who')).opacity === '1'");
        if (styled)
        {
            var dialog = await BoxAsync(page.Locator("#who .sheet-body"));
            dialog.Width.ShouldBeLessThan(Width / 2f, "a dialog, narrower than the window");
            Math.Abs(dialog.X + (dialog.Width / 2) - (Width / 2f)).ShouldBeLessThanOrEqualTo(2, "centred across");
            Math.Abs(dialog.Y + (dialog.Height / 2) - (Height / 2f)).ShouldBeLessThanOrEqualTo(2, "centred down");
            (await page.EvaluateAsync<string>("() => getComputedStyle(document.getElementById('who')).backgroundColor")).ShouldNotBe("rgb(255, 255, 255)", "the page behind is dimmed, not covered in white");
        }

        await CaptureAsync(page, "book-staff-dialog-desktop-1280.png");
        await page.GetByTestId("staff-any").ClickAsync();
        await page.ReachAsync(url => url.Contains("staff=any", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("staff-option").First).ToBeHiddenAsync();

        // The booking goes on a later day, which is open from its first hour. Run late in the afternoon, the day shown
        // first has only its last times left, and the longer visit of two services further on would find none there.
        var laterDay = page.Locator("[data-testid='day'][data-has-slots='true']:not([aria-current])").First;
        var laterDayAddress = (await laterDay.GetAttributeAsync("href")).ShouldNotBeNull();
        await laterDay.ClickAsync();
        await Assertions.Expect(page.Locator($"[data-testid='day'][aria-current='date'][href='{laterDayAddress}']")).ToHaveCountAsync(1);

        // A tapped time leaves the days and the times as they are on a desk too: the card is one element of the page,
        // and only it and the mark on the time change.
        await page.EvaluateAsync("() => { document.querySelector('.day-strip').dataset.kept = 'yes'; document.querySelector('.vt-times').dataset.kept = 'yes'; }");
        await page.GetByTestId("slot").First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("continue")).ToHaveCountAsync(1);
        await page.SettleBookingAsync();
        (await page.EvaluateAsync<string>("() => document.querySelector('.day-strip').dataset.kept + '/' + document.querySelector('.vt-times').dataset.kept")).ShouldBe("yes/yes");
        (await page.GetByTestId("slot").First.GetAttributeAsync("aria-current")).ShouldBe("true");
        (await page.GetByTestId("summary-when").TextContentAsync()).ShouldNotBeNull().ShouldContain("–", Case.Sensitive, "the card says from when to when");
        await CaptureAsync(page, "book-time-desktop-1280.png");

        // The card stays in view while the page scrolls: on a shorter window, at the very bottom of the page.
        if (styled)
        {
            const int shortWindow = 520;
            await page.SetViewportSizeAsync(Width, shortWindow);
            await page.EvaluateAsync("() => window.scrollTo(0, document.documentElement.scrollHeight)");
            (await page.EvaluateAsync<double>("() => window.scrollY")).ShouldBeGreaterThan(0, "the page is longer than this window");
            var side = await BoxAsync(page.GetByTestId("booking-side"));
            side.Y.ShouldBeGreaterThanOrEqualTo(0, "the card's top is in view");
            (side.Y + side.Height).ShouldBeLessThanOrEqualTo(shortWindow, "the card's foot is in view");
            Inside(await BoxAsync(page.GetByTestId("continue")), side).ShouldBeTrue("Continue is still inside the card");
            await page.SetViewportSizeAsync(Width, Height);
            await page.EvaluateAsync("() => window.scrollTo(0, 0)");
        }

        // Another service: the list at the left, what the booking holds so far in a card at the right.
        await page.GetByTestId("add-service").ClickAsync();
        await page.ReachAsync(url => url.Contains("add=", StringComparison.Ordinal));
        (await page.GetByTestId("visit-so-far-name").AllTextContentsAsync()).ShouldBe(["Cut & blow-dry"]);
        (await page.GetByTestId("visit-so-far-staff").AllTextContentsAsync()).ShouldBe(["No preference"]);
        (await page.GetByTestId("visit-so-far-price").AllTextContentsAsync()).ShouldBe(["£45.00"]);
        (await page.GetByTestId("visit-so-far-total").TextContentAsync()).ShouldBe("£45.00");
        if (styled)
        {
            var side = await BoxAsync(page.GetByTestId("visit-so-far"));
            var list = await BoxAsync(page.GetByTestId("service-list"));
            side.X.ShouldBeGreaterThanOrEqualTo(list.X + list.Width, "the booking so far is a column at the right of the list");
            await Assertions.Expect(page.GetByTestId("back-to-booking-side")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("back-to-booking")).ToBeHiddenAsync();
        }

        await CaptureAsync(page, "book-add-desktop-1280.png");
        await page.GetByTestId("book-service").Filter(new LocatorFilterOptions { HasText = "Beard trim" }).ClickAsync();
        await page.ReachAsync(url => PageNavigationExtensions.IsStaffStep(url) && url.Contains("also=", StringComparison.Ordinal));

        // The added service has its own staff step (ADR 0104), which says which service it asks about.
        (await page.GetByTestId("staff-step-service-name").TextContentAsync()).ShouldBe("Beard trim");
        await Assertions.Expect(page.GetByTestId("staff-step-for")).ToBeVisibleAsync();

        // Both services in the card, one total. Reached by an address without the answer, the added one still waits
        // for who with, and a too-early Continue lights up its staff line inside the card, which stays in view.
        await page.GotoAsync(PageNavigationExtensions.WithoutStaffStep(page.Url));
        await page.ReachAsync(url => !PageNavigationExtensions.IsStaffStep(url));
        (await page.GetByTestId("visit-line").CountAsync()).ShouldBe(2);
        (await page.GetByTestId("summary-total").TextContentAsync()).ShouldBe("£60.00");
        (await page.GetByTestId("summary-duration").TextContentAsync()).ShouldBe("65 min");
        await page.GetByTestId("slot").First.ClickAsync();
        await page.SettleBookingAsync();
        await page.GetByTestId("continue-off").ClickAsync();
        (await page.EvaluateAsync<bool>("() => document.getElementById('staff-line-1').matches(':target')")).ShouldBeTrue();
        if (styled)
        {
            var side = await BoxAsync(page.GetByTestId("booking-side"));
            side.Y.ShouldBeGreaterThanOrEqualTo(0);
            (side.Y + side.Height).ShouldBeLessThanOrEqualTo(Height);
            Inside(await BoxAsync(page.Locator("#staff-line-1")), side).ShouldBeTrue("the staff line that waits is in the card");
        }

        await CaptureAsync(page, "book-several-desktop-1280.png");

        await page.GetByTestId("line-change-staff").ClickAsync();
        await page.WaitForFunctionAsync("() => getComputedStyle(document.getElementById('who-1')).opacity === '1'");
        await page.GetByTestId("line-staff-option").First.ClickAsync();
        await page.ReachAsync(url => url.Contains("with=", StringComparison.Ordinal));
        await page.GetByTestId("slot").First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("continue")).ToHaveCountAsync(1);
        await page.SettleBookingAsync();
        await page.GetByTestId("continue").ClickAsync();
        await page.ReachAsync("**/details?*");

        (await page.GetByTestId("summary-service").TextContentAsync()).ShouldNotBeNull().ShouldContain("Cut & blow-dry + Beard trim");
        await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
        await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
        await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
        await page.GetByTestId("submit-details").ClickAsync();
        await page.ReachAsync("**/book/verify/*");
        await page.GetByTestId("code").FillAsync(app.Sms.LastCodeFor("+447700" + suffix).ShouldNotBeNull("the code SMS went to the typed number"));
        await page.GetByTestId("submit-code").ClickAsync();
        await page.ReachAsync("**/book/done/*");
        (await page.GetByTestId("done-service").TextContentAsync()).ShouldBe("Cut & blow-dry + Beard trim");
    }

    private static async Task<LocatorBoundingBoxResult> BoxAsync(ILocator locator) => (await locator.BoundingBoxAsync()).ShouldNotBeNull();

    /// <summary>The inner box lies within the outer one (a pixel of rounding allowed).</summary>
    private static bool Inside(LocatorBoundingBoxResult inner, LocatorBoundingBoxResult outer)
        => inner.X >= outer.X - 1 && inner.Y >= outer.Y - 1 && inner.X + inner.Width <= outer.X + outer.Width + 1 && inner.Y + inner.Height <= outer.Y + outer.Height + 1;

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");

    /// <summary>No sideways scroll (when styled), a screenshot for the PR and an axe pass.</summary>
    private static async Task CaptureAsync(IPage page, string fileName)
    {
        await page.SettleBookingAsync();
        if (await StylesheetLoadedAsync(page))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(fileName + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}