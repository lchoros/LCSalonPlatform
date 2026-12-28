using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The row of days never rests on a cut day (ADR 0130; the owner, 2026-12-09: "that one day cut in half?"). On a phone
/// five whole days fill the row from the page's left margin to its right one; a swipe, a script scroll, the end of the
/// fourteen days, a later day in the address and a tap all leave whole days; larger text shows fewer days, still
/// whole and readable; a desk shows as many as keep the tall tile. The same on the client's change page. Layout is
/// asserted only where the stylesheet is loaded (CI serves pages without it); the walk runs everywhere.
/// </summary>
public class WholeDaysInTheRowE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const double Margin = 16;
    private const double Gap = 8;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly (string Name, int Minutes, decimal Price)[] Services =
    [
        ("Cut & blow-dry", 45, 45m),
        ("Full head colour", 90, 85m),
    ];

    /// <summary>
    /// What the row shows now, measured in the page: the row's content box, its visible box, and every tile that can be
    /// seen. A tile counts as seen when any part of it is inside the visible box (the padding box, where a scrolled row
    /// still paints), and as whole when it is inside the content box.
    /// </summary>
    private const string MeasureScript = """
        () => {
            const row = document.querySelector('[data-testid=date-strip]');
            const style = getComputedStyle(row);
            const box = row.getBoundingClientRect();
            const paddingLeft = box.left + row.clientLeft;
            const paddingRight = paddingLeft + row.clientWidth;
            const left = paddingLeft + parseFloat(style.paddingLeft);
            const right = paddingRight - parseFloat(style.paddingRight);
            const tiles = [...row.querySelectorAll('[data-testid=day]')];
            const seen = tiles.map((tile, index) => ({ tile, index, r: tile.getBoundingClientRect() }))
                .filter(t => t.r.right > paddingLeft + 0.5 && t.r.left < paddingRight - 0.5);
            const inside = (r, outer) => r.left >= outer.left - 1 && r.right <= outer.right + 1 && r.top >= outer.top - 1 && r.bottom <= outer.bottom + 1;
            const chosen = row.querySelector('[aria-current=date]');
            const chosenBox = chosen?.getBoundingClientRect();
            return {
                left, right,
                shown: seen.length,
                cut: seen.filter(t => t.r.left < left - 1 || t.r.right > right + 1).map(t => t.index),
                firstGap: seen.length ? seen[0].r.left - left : -1,
                lastGap: seen.length ? right - seen[seen.length - 1].r.right : -1,
                firstIndex: seen.length ? seen[0].index : -1,
                lastIndex: seen.length ? seen[seen.length - 1].index : -1,
                count: tiles.length,
                width: seen.length ? seen[0].r.width : 0,
                height: seen.length ? seen[0].r.height : 0,
                chosenWhole: !!chosenBox && chosenBox.left >= left - 1 && chosenBox.right <= right + 1,
                textInside: seen.every(t => [...t.tile.children].filter(c => c.getClientRects().length).every(c => inside(c.getBoundingClientRect(), t.r))),
                pageWidth: document.documentElement.scrollWidth,
            };
        }
        """;

    /// <summary>Waits until the row has stopped moving: the same position for several frames running.</summary>
    private const string SettleScript = """
        async () => {
            const row = document.querySelector('[data-testid=date-strip]');
            let last = -1, same = 0;
            while (same < 8) {
                await new Promise(done => requestAnimationFrame(done));
                same = row.scrollLeft === last ? same + 1 : 0;
                last = row.scrollLeft;
            }
        }
        """;

    private sealed record Row(
        double Left,
        double Right,
        int Shown,
        int[] Cut,
        double FirstGap,
        double LastGap,
        int FirstIndex,
        int LastIndex,
        int Count,
        double Width,
        double Height,
        bool ChosenWhole,
        bool TextInside,
        int PageWidth);

    [Fact]
    public async Task On_a_phone_the_row_of_days_shows_five_whole_days_wherever_it_rests()
    {
        await ArrangeAsync();
        foreach (var width in new[] { 320, 360, 390, 412, 430 })
        {
            await using var context = await PhoneAsync(width);
            var page = await context.NewPageAsync();
            var timePage = await OpenTimePageAsync(page);
            if (!await StyledAsync(page))
            {
                continue;
            }

            var expectedWidth = (width - (2 * Margin) - (4 * Gap)) / 5;
            var label = $"{width} px";

            // Opened: five whole days, the first at the left margin, the fifth at the right one.
            var row = await MeasureAsync(page);
            row.Count.ShouldBe(14, label);
            ShouldBeWholeDays(row, 5, label + ", opened");
            row.Left.ShouldBe(Margin, 1, label + ": the row starts at the page's margin");
            row.Right.ShouldBe(width - Margin, 1, label + ": the row ends at the page's margin");
            row.Width.ShouldBe(expectedWidth, 1, label + ": the tile takes its width from the row");
            row.Height.ShouldBeGreaterThan(row.Width, label + ": a day is a tall rectangle (ADR 0080)");
            row.Width.ShouldBeGreaterThanOrEqualTo(44, label + ": a tap target");
            row.TextInside.ShouldBeTrue(label + ": the weekday and the number are inside the tile");
            row.PageWidth.ShouldBeLessThanOrEqualTo(width, label + ": nothing scrolls sideways");

            // Scrolled by an arbitrary amount, it comes to rest on whole days.
            await ScrollByAsync(page, 137);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, label + ", after 137 px");
            row.FirstIndex.ShouldBeGreaterThan(0, label + ": the row did move");

            // Its far end shows the last five days.
            await ScrollByAsync(page, 10_000);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, label + ", at the end");
            row.LastIndex.ShouldBe(13, label + ": the end shows the fourteenth day");

            // A later day in the address: the chosen day is whole when the page opens.
            var later = (await page.GetByTestId("day").Nth(11).GetAttributeAsync("href")).ShouldNotBeNull();
            (await page.GotoAsync(new Uri(new Uri(timePage), later).ToString())).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.ReachAsync(url => url.Contains("date=", StringComparison.Ordinal));
            await page.EvaluateAsync(SettleScript);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, label + ", opened on the twelfth day");
            row.ChosenWhole.ShouldBeTrue(label + ": the chosen day is in view");
            if (width is 390 or 430)
            {
                await CaptureAsync(page, $"book-days-whole-mobile-{width}.png");
            }

            // Back at the start, a tap on the last day in view: it is chosen, whole, and the row is still on whole days.
            await ScrollByAsync(page, -10_000);
            var tapped = page.GetByTestId("day").Nth(4);
            var tappedHref = (await tapped.GetAttributeAsync("href")).ShouldNotBeNull();
            await tapped.TapAsync();
            await page.ReachAsync(url => url.EndsWith(tappedHref.Split('#')[0], StringComparison.Ordinal));
            await page.SettleBookingAsync();
            await page.EvaluateAsync(SettleScript);
            (await page.GetByTestId("day").Nth(4).GetAttributeAsync("aria-current")).ShouldBe("date", label);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, label + ", after a tap");
            row.ChosenWhole.ShouldBeTrue(label + ": the tapped day is in view");
        }

        await app.ClearBookingDataAsync(Slug);
    }

    [Fact]
    public async Task The_chosen_day_comes_into_view_when_the_page_gets_narrower()
    {
        // Opened where all fourteen days fit, there is nothing to scroll; then the phone is turned. A slow phone can also
        // lay the page out at its own width only after the script has run.
        await ArrangeAsync();
        await using var context = await PhoneAsync(1400);
        var page = await context.NewPageAsync();
        var timePage = await OpenTimePageAsync(page);
        var later = (await page.GetByTestId("day").Nth(11).GetAttributeAsync("href")).ShouldNotBeNull();
        (await page.GotoAsync(new Uri(new Uri(timePage), later).ToString())).ShouldNotBeNull().Ok.ShouldBeTrue();
        if (await StyledAsync(page))
        {
            await page.SetViewportSizeAsync(390, 844);
            await page.EvaluateAsync(SettleScript);
            var row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, "turned to 390 px");
            row.ChosenWhole.ShouldBeTrue("the chosen day is in view");
        }

        await app.ClearBookingDataAsync(Slug);
    }

    [Fact]
    public async Task A_day_has_its_full_width_at_once()
    {
        // While the days grew to their width, the script that brings the chosen one into view measured them too early and
        // left it out of sight, now and then, where the page was drawn late.
        await ArrangeAsync();
        await using var context = await PhoneAsync(390);
        var page = await context.NewPageAsync();
        await OpenTimePageAsync(page);
        if (await StyledAsync(page))
        {
            var widths = await page.EvaluateAsync<double[]>("""
                async () => {
                    const row = document.querySelector('[data-testid=date-strip]'), day = row.querySelector('[data-testid=day]');
                    const width = () => day.getBoundingClientRect().width;
                    const before = width();
                    row.style.width = '300px';
                    const atOnce = width();
                    await new Promise(done => setTimeout(done, 400));
                    return [before, atOnce, width()];
                }
                """);
            widths[2].ShouldBeLessThan(widths[0], "the day did get narrower");
            widths[1].ShouldBe(widths[2], 0.5, "at once, not little by little");
        }

        await app.ClearBookingDataAsync(Slug);
    }

    [Fact]
    public async Task With_large_text_fewer_days_show_still_whole_and_readable()
    {
        await ArrangeAsync();
        await using var context = await PhoneAsync(390);
        var page = await context.NewPageAsync();
        await OpenTimePageAsync(page);
        if (!await StyledAsync(page))
        {
            return;
        }

        // A reader who set a larger default text size: twice the usual 16 px.
        await page.EvaluateAsync("() => { document.documentElement.style.fontSize = '32px'; }");
        await ScrollByAsync(page, 0);
        var row = await MeasureAsync(page);
        row.Shown.ShouldBeLessThan(5, "fewer days fit when the text is twice the size");
        ShouldBeWholeDays(row, row.Shown, "large text");
        row.TextInside.ShouldBeTrue("the weekday and the number are not clipped");
        row.Height.ShouldBeGreaterThan(row.Width, "still a tall rectangle");
        row.Width.ShouldBeGreaterThanOrEqualTo(44, "a tap target");

        await ScrollByAsync(page, 137);
        row = await MeasureAsync(page);
        ShouldBeWholeDays(row, row.Shown, "large text, after 137 px");
        await CaptureAsync(page, "book-days-whole-large-text-mobile-390.png");
        await app.ClearBookingDataAsync(Slug);
    }

    [Fact]
    public async Task On_a_desk_the_row_of_days_shows_whole_tall_days_too()
    {
        await ArrangeAsync();
        foreach (var (width, days) in new[] { (640, 10), (768, 11), (1024, 9), (1280, 11) })
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = 800 } });
            var page = await context.NewPageAsync();
            await OpenTimePageAsync(page);
            if (!await StyledAsync(page))
            {
                continue;
            }

            var label = $"{width} px";
            var row = await MeasureAsync(page);
            ShouldBeWholeDays(row, days, label + ", opened");
            row.Height.ShouldBeGreaterThan(row.Width, label + ": a day is a tall rectangle (ADR 0080)");
            row.Width.ShouldBeGreaterThanOrEqualTo(44, label);
            if (width is 640 or 1280)
            {
                await CaptureAsync(page, $"book-days-whole-desktop-{width}.png");
            }

            await ScrollByAsync(page, 137);
            ShouldBeWholeDays(await MeasureAsync(page), days, label + ", after 137 px");
            await ScrollByAsync(page, 10_000);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, days, label + ", at the end");
            row.LastIndex.ShouldBe(13, label);
        }

        await app.ClearBookingDataAsync(Slug);
    }

    [Fact]
    public async Task The_change_page_shows_five_whole_days_on_a_phone()
    {
        var tenantId = await ArrangeAsync();
        var digits = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var (appointmentId, _, _) = await app.AddVisitAsync(tenantId, "Ivy", "Whole" + digits, Duration.FromDays(4), deposit: 0m, phoneE164: "+447700" + digits);
        string? token = null;
        await app.InTenantAsync(tenantId, async services =>
            token = await services.GetRequiredService<SalonDbContext>().Appointments.Where(a => a.Id == appointmentId).Select(a => a.PublicToken).SingleAsync());
        try
        {
            const int width = 390;
            await using var context = await PhoneAsync(width);
            var page = await context.NewPageAsync();
            var changePage = $"{app.TenantUrl(Slug)}/book/change/{Uri.EscapeDataString(token.ShouldNotBeNull())}";
            (await page.GotoAsync(changePage)).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.ProveVisitByTextAsync(app, "+447700" + digits);
            await page.ReachAsync("**/book/change/*");
            (await page.GetByTestId("day").CountAsync()).ShouldBe(14);
            if (!await StyledAsync(page))
            {
                return;
            }

            await page.EvaluateAsync(SettleScript);
            var row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, "change page, opened");
            row.Left.ShouldBe(Margin, 1, "the row starts at the page's margin");
            row.Right.ShouldBe(width - Margin, 1, "the row ends at the page's margin");
            row.Width.ShouldBe((width - (2 * Margin) - (4 * Gap)) / 5, 1, "the same tiles as the time page");
            row.Height.ShouldBeGreaterThan(row.Width, "a day is a tall rectangle (ADR 0080)");
            row.TextInside.ShouldBeTrue("the weekday, number and month are inside the tile");
            row.PageWidth.ShouldBeLessThanOrEqualTo(width, "nothing scrolls sideways");

            await ScrollByAsync(page, 137);
            ShouldBeWholeDays(await MeasureAsync(page), 5, "change page, after 137 px");
            await ScrollByAsync(page, 10_000);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, "change page, at the end");
            row.LastIndex.ShouldBe(13);

            // The twelfth day in the address: the chosen day is whole when the page opens.
            var later = (await page.GetByTestId("day").Nth(11).GetAttributeAsync("href")).ShouldNotBeNull();
            (await page.GotoAsync(new Uri(new Uri(changePage), later).ToString())).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.ReachAsync(url => url.Contains("date=", StringComparison.Ordinal));
            await page.EvaluateAsync(SettleScript);
            row = await MeasureAsync(page);
            ShouldBeWholeDays(row, 5, "change page, opened on the twelfth day");
            row.ChosenWhole.ShouldBeTrue("the chosen day is in view");
            await CaptureAsync(page, "book-change-days-whole-mobile-390.png");
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private static void ShouldBeWholeDays(Row row, int days, string label)
    {
        row.Cut.ShouldBeEmpty($"{label}: no day is cut");
        row.Shown.ShouldBe(days, $"{label}: whole days in view");
        row.FirstGap.ShouldBe(0, 1, $"{label}: the first day rests at the left margin");
        row.LastGap.ShouldBe(0, 1, $"{label}: the last day rests at the right margin");
    }

    private async Task<Guid> ArrangeAsync()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", Services);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        return tenantId;
    }

    private Task<IBrowserContext> PhoneAsync(int width) => app.Browser.NewContextAsync(new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = width, Height = 844 },
        IsMobile = true,
        HasTouch = true,
    });

    /// <summary>From the list of services to the time page, "anyone available" answered; returns its address.</summary>
    private async Task<string> OpenTimePageAsync(IPage page)
    {
        (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByTestId("book-service").First.ClickAsync();
        await page.ReachAsync("**/book/*/staff");
        await page.ChooseAnyoneAsync();
        (await page.GetByTestId("day").CountAsync()).ShouldBe(14);
        await page.EvaluateAsync(SettleScript);
        return page.Url;
    }

    private static async Task ScrollByAsync(IPage page, int pixels)
    {
        await page.EvaluateAsync("px => { document.querySelector('[data-testid=date-strip]').scrollLeft += px; }", pixels);
        await page.EvaluateAsync(SettleScript);
    }

    private static async Task<Row> MeasureAsync(IPage page)
    {
        var json = await page.EvaluateAsync<JsonElement>(MeasureScript);
        return json.Deserialize<Row>(Json).ShouldNotBeNull();
    }

    private static Task<bool> StyledAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");

    private static async Task CaptureAsync(IPage page, string fileName)
        => await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
}