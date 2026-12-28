using System.Diagnostics;
using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using NodaTime;
using NodaTime.Text;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The M1 gate (ADR 0014): a client on a 390 px phone taps a service, taps a free time, types their details, reads the
/// SMS code from their "phone" (the recording sender) and types it, and lands on the confirmation — in under 60 seconds
/// of wall time. Each of the four screens is captured, passes axe and does not scroll sideways.
/// </summary>
public class PublicBookingE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;
    private static readonly TimeSpan Gate = TimeSpan.FromSeconds(60);

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
        ("Beard trim", 20, 15m),
    ];

    [Fact]
    public async Task A_client_books_on_a_phone_in_under_60_seconds()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        try
        {
            await BookAsync(suffixSeed: Random.Shared.Next(100_000, 999_999));
        }
        finally
        {
            // Other classes replace this salon's services and staff; the booking must not hold a foreign key on them.
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private async Task BookAsync(int suffixSeed)
    {
        // Unique per run: the per-phone code limit is three an hour and earlier runs may have used the number.
        var suffix = suffixSeed.ToString(CultureInfo.InvariantCulture);
        var phoneE164 = "+447700" + suffix;

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
            IsMobile = true,
            HasTouch = true,
        });
        var page = await context.NewPageAsync();
        var interaction = new Stopwatch();
        var total = Stopwatch.StartNew();

        // Step 1: the service.
        interaction.Start();
        (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        (await page.GetByTestId("book-service").CountAsync()).ShouldBe(Services.Length);
        interaction.Stop();
        await CaptureAsync(page, "book-services-mobile-390.png");
        // What the salon wrote about a service: two lines under its row, all of it in a sheet on a tap, and a way back.
        await Assertions.Expect(page.GetByTestId("service-sheet-text")).ToBeHiddenAsync();
        await page.GetByTestId("service-about").TapAsync();
        await Assertions.Expect(page.GetByTestId("service-sheet-text")).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("() => getComputedStyle(document.querySelector('[data-testid=service-sheet]')).opacity === '1'");
        (await page.GetByTestId("service-sheet-text").TextContentAsync()).ShouldNotBeNull().ShouldEndWith("very thick hair.");
        await CaptureAsync(page, "book-service-about-mobile-390.png");
        await page.GetByTestId("service-sheet-back").TapAsync();
        await Assertions.Expect(page.GetByTestId("service-sheet-text")).ToBeHiddenAsync();
        interaction.Start();
        await page.GetByTestId("book-service").First.TapAsync();
        await page.ReachAsync("**/book/*/staff");

        // Step 2 is who with (ADR 0104): after the service the person matters most to a client, so it has a page of
        // its own before the days and times. "Anyone available" first, then each person who does the service.
        (await page.GetByTestId("staff-step-service-name").TextContentAsync()).ShouldBe("Cut & blow-dry");
        (await page.GetByTestId("step-short").TextContentAsync()).ShouldBe("Step 1 of 3");
        await Assertions.Expect(page.GetByTestId("staff-step-any")).ToBeVisibleAsync();
        (await page.GetByTestId("staff-step-option").CountAsync()).ShouldBeGreaterThan(1, "more than one person does the cut in the demo salon");
        interaction.Stop();
        var staffAxe = await page.RunAxe();
        staffAxe.Violations.ShouldBeEmpty(string.Join("; ", staffAxe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        await CaptureAsync(page, "book-staff-step-mobile-390.png");
        interaction.Start();

        // The time page reached without an answer (a message's "a time came up" link, an address from before the staff
        // step) shows the days and times at once (the owner, 2026-11-25); nobody is chosen for the client, and the
        // staff line says so. Who with is answered in a sheet the staff line opens, and the answer keeps the time.
        await page.GotoAsync(PageNavigationExtensions.WithoutStaffStep(page.Url));
        await page.ReachAsync(url => !PageNavigationExtensions.IsStaffStep(url));
        (await page.GetByTestId("service-name").TextContentAsync()).ShouldBe("Cut & blow-dry");
        await Assertions.Expect(page.GetByTestId("staff-required")).ToBeVisibleAsync();
        (await page.GetByTestId("summary-staff").TextContentAsync()).ShouldBe("Not chosen yet");
        (await page.GetByTestId("day").CountAsync()).ShouldBe(14);
        await Assertions.Expect(page.GetByTestId("staff-option").First).ToBeHiddenAsync();
        await page.GetByTestId("slot").First.TapAsync();
        // Continue stays grey until who with is answered too (the owner, 2026-11-25): a tap does not go on, it points
        // at the staff line, which lights up; the button there opens the sheet. The tapped time is swapped into the
        // page in place, so the walk waits until Continue points at the staff line before tapping it: tapped a moment
        // too soon it still pointed at "choose a time first", and this step failed now and then on a busy machine.
        await Assertions.Expect(page.GetByTestId("continue-off")).ToHaveAttributeAsync("href", "#staff-line-0");
        await page.GetByTestId("continue-off").TapAsync();
        (await page.EvaluateAsync<bool>("() => document.getElementById(\"staff-line-0\").matches(\":target\")")).ShouldBeTrue();
        page.Url.ShouldNotContain("/details");
        await page.GetByTestId("change-staff").TapAsync();
        await Assertions.Expect(page.GetByTestId("staff-option").First).ToBeVisibleAsync();
        (await page.Locator("[data-testid=staff-picker] [aria-current=true]").CountAsync()).ShouldBe(0);
        // The sheet comes up over a fifth of a second; the check is of the sheet, not of the fade.
        await page.WaitForFunctionAsync("() => getComputedStyle(document.getElementById(\"who\")).opacity === \"1\"");
        var whoAxe = await page.RunAxe();
        whoAxe.Violations.ShouldBeEmpty(string.Join("; ", whoAxe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        await CaptureAsync(page, "book-who-with-mobile-390.png");
        await page.GetByTestId("staff-any").TapAsync();
        await page.ReachAsync(url => url.Contains("staff=any", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("staff-required")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("staff-option").First).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("continue")).ToHaveCountAsync(1);
        (await page.GetByTestId("summary-staff").TextContentAsync()).ShouldBe("No preference");
        // "Change" opens the sheet again and its cross closes it.
        await page.GetByTestId("change-staff").TapAsync();
        await Assertions.Expect(page.GetByTestId("staff-option").First).ToBeVisibleAsync();
        await page.GetByTestId("staff-close").TapAsync();
        await Assertions.Expect(page.GetByTestId("staff-option").First).ToBeHiddenAsync();
        (await page.GetByTestId("staff-any").GetAttributeAsync("aria-current")).ShouldBe("true");
        (await page.GetByTestId("day").CountAsync()).ShouldBe(14);

        // The strip pages to later days and back (ADR 0079): the horizon is further than two weeks.
        await page.GetByTestId("later-days").TapAsync();
        await Assertions.Expect(page.GetByTestId("earlier-days")).ToHaveCountAsync(1);
        await page.GetByTestId("earlier-days").TapAsync();
        await Assertions.Expect(page.GetByTestId("earlier-days")).ToHaveCountAsync(0);

        var slots = page.GetByTestId("slot");
        (await slots.CountAsync()).ShouldBeGreaterThan(0, "the demo rota has free times within two weeks");
        (await page.GetByTestId("slot-group").CountAsync()).ShouldBeGreaterThan(0, "free times read in parts of the day");
        var chosenTime = (await slots.First.TextContentAsync())!.Trim();
        interaction.Stop();
        await CaptureAsync(page, "book-slots-mobile-390.png");
        await CaptureDesktopAsync(page.Url, "book-slots-desktop-1280.png");
        interaction.Start();
        // A tapped time must not rebuild the days or the list of times (the owner, 2026-11-26: "days boxes shouldn't
        // flash when choosing time"): the very same elements are on the page afterwards, and only the mark has moved.
        await page.EvaluateAsync("() => { document.querySelector(\".day-strip\").dataset.kept = \"yes\"; document.querySelector(\".vt-times\").dataset.kept = \"yes\"; }");
        await slots.First.TapAsync();
        await Assertions.Expect(page.GetByTestId("continue")).ToHaveCountAsync(1);
        (await page.EvaluateAsync<string>("() => document.querySelector(\".day-strip\").dataset.kept + \"/\" + document.querySelector(\".vt-times\").dataset.kept")).ShouldBe("yes/yes");
        (await slots.First.GetAttributeAsync("aria-current")).ShouldBe("true");

        // The tap only selects; the Continue bar carries the time to the details (ADR 0080).
        await page.GetByTestId("continue").TapAsync();
        await page.ReachAsync("**/details?*");

        // Step 3: details.
        (await page.GetByTestId("summary-service").TextContentAsync()).ShouldNotBeNull().ShouldContain("Cut & blow-dry");
        (await page.GetByTestId("summary-staff").TextContentAsync()).ShouldNotBeNull().ShouldContain("Anyone available");
        (await page.GetByTestId("summary-when").TextContentAsync()).ShouldNotBeNull().ShouldContain(chosenTime);
        await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync("Olivia");
        await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync("Brown");
        await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + suffix);
        await page.GetByTestId("marketing-consent").CheckAsync();
        interaction.Stop();
        await CaptureAsync(page, "book-details-mobile-390.png");
        interaction.Start();
        await page.GetByTestId("submit-details").TapAsync();
        await page.ReachAsync("**/book/verify/*");

        // Step 4: the code, read from the "phone".
        (await page.GetByTestId("code-sent-to").TextContentAsync()).ShouldNotBeNull().ShouldContain("+44•••••••" + suffix[^3..]);
        var code = app.Sms.LastCodeFor(phoneE164).ShouldNotBeNull("the code SMS went to the typed number");
        interaction.Stop();
        await CaptureAsync(page, "book-verify-mobile-390.png");
        interaction.Start();
        await page.GetByTestId("code").FillAsync(code);
        await page.GetByTestId("submit-code").TapAsync();
        await page.ReachAsync("**/book/done/*");
        (await page.GetByTestId("done-title").TextContentAsync()).ShouldBe("Your appointment is booked");
        interaction.Stop();
        total.Stop();

        (await page.GetByTestId("done-service").TextContentAsync()).ShouldBe("Cut & blow-dry");
        (await page.GetByTestId("done-when").TextContentAsync()).ShouldNotBeNull().ShouldContain(chosenTime);
        (await page.GetByTestId("done-salon").TextContentAsync()).ShouldBe("Studio 20");
        (await page.GetByTestId("cancel-link").GetAttributeAsync("href")).ShouldNotBeNull().ShouldStartWith("/book/cancel/");
        await CaptureAsync(page, "book-done-mobile-390.png");

        // A change of plan (ADR 0021): the link on the confirmation, the days as far ahead as a new booking has them (ADR
        // 0167), one tap on another time, and the visit has moved.
        await page.GetByTestId("change-link").TapAsync();
        await page.ReachAsync("**/book/change/*");
        (await page.GetByTestId("change-when").TextContentAsync()).ShouldNotBeNull().ShouldContain(chosenTime);
        await CaptureAsync(page, "book-change-mobile-390.png");
        (await page.GetByTestId("slot").First.TextContentAsync()).ShouldNotBeNull().Trim().ShouldNotBe(chosenTime, "the time the visit already has is not offered back");
        await page.GetByTestId("day").Last.TapAsync();
        await SettleSwapAsync(page);
        await page.GetByTestId("later-days").TapAsync();
        await Assertions.Expect(page.GetByTestId("earlier-days")).ToHaveCountAsync(1);
        await SettleSwapAsync(page);
        await ChosenDayShouldBeInSightAsync(page);
        await page.GetByTestId("later-days").TapAsync();
        await page.ReachAsync(url => url.Contains($"from={Ahead(28)}", StringComparison.Ordinal));
        await page.GetByTestId("earlier-days").TapAsync();
        await page.ReachAsync(url => url.Contains($"from={Ahead(14)}", StringComparison.Ordinal));
        await SettleSwapAsync(page);
        await ChosenDayShouldBeInSightAsync(page);
        await CaptureAsync(page, "book-change-later-days-mobile-390.png");
        await CaptureDesktopAsync(page.Url, "book-change-later-days-desktop-1280.png", await context.StorageStateAsync());
        var newDay = (await page.GetByTestId("selected-day").TextContentAsync()).ShouldNotBeNull().Trim();
        var newSlot = page.GetByTestId("slot").Nth(Math.Min(3, await page.GetByTestId("slot").CountAsync() - 1));
        var newTime = (await newSlot.TextContentAsync()).ShouldNotBeNull().Trim();
        await newSlot.TapAsync();
        (await page.GetByTestId("change-result").TextContentAsync()).ShouldNotBeNull().ShouldContain("Your appointment has been moved.");
        (await page.GetByTestId("change-when").TextContentAsync()).ShouldNotBeNull().ShouldContain(newDay);
        (await page.GetByTestId("change-when").TextContentAsync()).ShouldNotBeNull().ShouldContain(newTime);
        await CaptureAsync(page, "book-changed-mobile-390.png");

        // The short address a text carries (ADR 0031) forwards to the page of that visit.
        var token = page.Url[(page.Url.LastIndexOf('/') + 1)..];
        token.Length.ShouldBe(22, "the link in a text is short enough for one text");
        var linkPage = await page.Context.NewPageAsync();
        await linkPage.GotoAsync($"{app.TenantUrl(Slug)}/v/{token}");
        await linkPage.ReachAsync($"**/book/cancel/{token}");
        (await linkPage.GetByTestId("confirm-cancel").IsVisibleAsync()).ShouldBeTrue();
        await linkPage.CloseAsync();

        // The same phone comes back: the code it entered signed it in (ADR 0102), so nothing is asked a second time,
        // and "not you?" leaves an empty form: neither the card's name nor what the device remembered (ADR 0014).
        await page.GetByTestId("book-another").TapAsync();
        await page.ReachAsync("**/book");
        await page.GetByTestId("book-service").First.TapAsync();
        await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
        await page.ChooseAnyoneAsync();
        // Not the first: at some hours that is the time the visit has just moved to, which rightly leads to its
        // confirmation instead (ADR 0151).
        await page.TapSlotAsync(3);
        await page.GetByTestId("continue").TapAsync();
        await page.ReachAsync("**/details?*");
        (await page.GetByTestId("signed-in-name").TextContentAsync()).ShouldBe("Olivia Brown");
        (await page.GetByTestId("signed-in-phone").TextContentAsync()).ShouldNotBeNull().ShouldContain("+44•••••••" + suffix[^3..]);
        (await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).CountAsync()).ShouldBe(0, "a signed-in client types nothing");
        (await page.GetByTestId("submit-confirm").IsVisibleAsync()).ShouldBeTrue();
        await CaptureAsync(page, "book-signed-in-mobile-390.png");
        await page.GetByTestId("signed-in-not-you").TapAsync();
        await Assertions.Expect(page.GetByTestId("sign-in-offer")).ToBeVisibleAsync();
        (await page.GetByTestId("signed-in").CountAsync()).ShouldBe(0);
        (await page.GetByTestId("prefilled").CountAsync()).ShouldBe(0);
        (await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).InputValueAsync()).ShouldBe(string.Empty);
        (await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).InputValueAsync()).ShouldBe(string.Empty);
        await CaptureAsync(page, "book-sign-in-offer-mobile-390.png");

        interaction.Elapsed.ShouldBeLessThan(Gate, $"the client's taps and typing took {interaction.Elapsed.TotalSeconds:F1} s (whole test {total.Elapsed.TotalSeconds:F1} s including screenshots and axe)");
        await File.WriteAllTextAsync(
            Path.Combine(KestrelAppFixture.ScreenshotDirectory, "book-timing.txt"),
            $"interaction {interaction.Elapsed.TotalSeconds:F1} s; with screenshots and axe {total.Elapsed.TotalSeconds:F1} s");
    }

    /// <summary>The same step on a 1280 px desktop (goal 4 of the UX pass): a centred column of the same components, axe clean.</summary>
    private async Task CaptureDesktopAsync(string url, string fileName, string? signedInAs = null)
    {
        const int desktopWidth = 1280;
        await using var desktop = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = desktopWidth, Height = 800 }, StorageState = signedInAs });
        var page = await desktop.NewPageAsync();
        (await page.GotoAsync(url)).ShouldNotBeNull().Ok.ShouldBeTrue();
        await CaptureAsync(page, fileName, desktopWidth);
    }

    /// <summary>A date the salon counts from today, as an address carries it.</summary>
    private static string Ahead(int days)
        => LocalDatePattern.Iso.Format(SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["Europe/London"]).Date.PlusDays(days));

    /// <summary>Waits until what a tap on the change page fetched is in place and has come up from pale.</summary>
    private static async Task SettleSwapAsync(IPage page)
        => await page.WaitForFunctionAsync("() => !document.querySelector('main[aria-busy]') && !document.getAnimations().some(a => a.playState === 'running')");

    /// <summary>However far the row was slid before, the day the times are of can be seen (only with the stylesheet present).</summary>
    private static async Task ChosenDayShouldBeInSightAsync(IPage page)
        => (await page.EvaluateAsync<bool>("""
            () => {
                const row = document.querySelector('[data-testid=date-strip]').getBoundingClientRect();
                const day = document.querySelector('[data-testid=day][aria-current=date]').getBoundingClientRect();
                return !Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0) || (day.left >= row.left - 1 && day.right <= row.right + 1);
            }
            """)).ShouldBeTrue("the chosen day is in sight");

    /// <summary>Full-page screenshot, no horizontal scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string fileName, int width = Width)
    {
        await page.SettleBookingAsync();
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width, fileName);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(fileName + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}