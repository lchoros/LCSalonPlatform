using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The deposit said before booking is the one asked for (ADR 0170). The salon asks everybody for a fifth; one client
/// always pays in full and another never. The first books as a visitor, is told £9, types the code and is shown £45
/// before anything is booked; next time, signed in, they see it at once. The second is told that there is none.
/// </summary>
public class OwnDepositE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";

    [Fact]
    public async Task A_client_with_their_own_deposit_sees_it_before_the_visit_is_booked()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.AskForDepositAsync(tenantId, 20m);
        // Numbers no earlier run can have left behind: a number gets three codes an hour.
        var digits = Random.Shared.Next(100_000, 899_999);
        var (full, never) = (digits.ToString(CultureInfo.InvariantCulture), (digits + 100_000).ToString(CultureInfo.InvariantCulture));
        await app.AddClientWithOwnDepositAsync(tenantId, "Olivia", "Full" + full, "+447700" + full, 100m);
        await app.AddClientWithOwnDepositAsync(tenantId, "Mia", "Never" + never, "+447700" + never, 0m);
        try
        {
            await using var phone = await NewContextAsync();
            var page = await phone.NewPageAsync();
            await BookAsVisitorAsync(page, "Olivia", "Full" + full, full);

            // Back on the last step: nothing is booked, and the real amount is there with one button.
            await page.ReachAsync("**/details?*recheck=true*");
            await Assertions.Expect(page.GetByTestId("deposit-recheck")).ToContainTextAsync("Your visit is not booked yet.");
            await Assertions.Expect(page.GetByTestId("deposit-terms")).ToContainTextAsync("A deposit of £45.00 secures this visit.");
            await CaptureAsync(page, "own-deposit-before-booking");
            await page.GetByTestId("submit-confirm").TapAsync();
            await page.ReachAsync("**/book/done/*");
            await Assertions.Expect(page.GetByTestId("done-deposit")).ToContainTextAsync("£45.00");
            await Assertions.Expect(page.GetByTestId("done-deposit-changed")).ToHaveCountAsync(0);

            // The next visit: signed in, so the amount is right from the start.
            await ChooseATimeAsync(page);
            await Assertions.Expect(page.GetByTestId("deposit-terms")).ToContainTextAsync("A deposit of £45.00 secures this visit.");
            await Assertions.Expect(page.GetByTestId("deposit-recheck")).ToHaveCountAsync(0);
            await CaptureAsync(page, "own-deposit-signed-in");

            // Somebody who never pays one was told £9 like anybody; the confirmation takes it back.
            await using var other = await NewContextAsync();
            var second = await other.NewPageAsync();
            await BookAsVisitorAsync(second, "Mia", "Never" + never, never);
            await second.ReachAsync("**/book/done/*");
            await Assertions.Expect(second.GetByTestId("done-deposit-changed")).ToContainTextAsync("The salon asks you for no deposit.");
            await Assertions.Expect(second.GetByTestId("done-deposit")).ToHaveCountAsync(0);
            await CaptureAsync(second, "own-deposit-none-after-all");

            // A time kept for a waiting client says the deposit before the one tap that books it.
            var (linkPath, _, _) = await app.KeepFreedTimeAsync(tenantId, "Wanda", "Waiting" + full, "+447701" + full);
            (await second.GotoAsync(app.TenantUrl(Slug) + linkPath)).ShouldNotBeNull().Ok.ShouldBeTrue();
            await Assertions.Expect(second.GetByTestId("held-deposit")).ToContainTextAsync("A deposit of £9.00 secures this visit.");
            await CaptureAsync(second, "own-deposit-kept-time");
        }
        finally
        {
            // Other classes replace this salon's services and staff, and expect its settings as they come.
            await app.ClearBookingDataAsync(Slug);
            await app.UseDefaultSettingsAsync(tenantId);
        }
    }

    private async Task BookAsVisitorAsync(IPage page, string firstName, string lastName, string digits)
    {
        await ChooseATimeAsync(page);
        await Assertions.Expect(page.GetByTestId("deposit-terms")).ToContainTextAsync("A deposit of £9.00 secures this visit.");
        await page.GetByLabel("First name", new PageGetByLabelOptions { Exact = true }).FillAsync(firstName);
        await page.GetByLabel("Last name", new PageGetByLabelOptions { Exact = true }).FillAsync(lastName);
        await page.GetByLabel("Mobile number", new PageGetByLabelOptions { Exact = true }).FillAsync("07700 " + digits);
        await page.GetByTestId("submit-details").TapAsync();
        await page.ReachAsync("**/book/verify/*");
        await page.GetByTestId("code").FillAsync(app.Sms.LastCodeFor("+447700" + digits).ShouldNotBeNull());
        await page.GetByTestId("submit-code").TapAsync();
    }

    private async Task ChooseATimeAsync(IPage page)
    {
        (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByTestId("book-service").First.TapAsync();
        await page.ReachAsync(url => url.Contains("/book/", StringComparison.Ordinal) && !url.EndsWith("/book", StringComparison.Ordinal));
        await page.ChooseAnyoneAsync();
        await page.GetByTestId("slot").First.TapAsync();
        await page.GetByTestId("continue").TapAsync();
        await page.ReachAsync("**/details?*");
    }

    private Task<IBrowserContext> NewContextAsync()
        => app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 }, HasTouch = true });

    /// <summary>The page on a phone and on a desk: no sideways scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string name)
    {
        await page.SettleBookingAsync();
        foreach (var width in new[] { 1280, 390 })
        {
            await page.SetViewportSizeAsync(width, 844);
            if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
            {
                (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width, name);
            }

            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"{name}-{width}.png"), FullPage = true });
        }

        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(name + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}