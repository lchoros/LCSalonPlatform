using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Services.Payments;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Payments;

/// <summary>
/// The desk gives money back for a visit (ADR 0168), on a phone and on a desktop: a paid £45 cut, where too much is
/// refused in words and £15 goes back in cash with its reason while the bill stays paid; then a visit cancelled after a
/// £20 part was paid, whose card leads to the bill where the £20 goes back. Every page passes axe and never scrolls sideways.
/// </summary>
public class VisitRefundE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Theory]
    [InlineData(390, 844, "mobile-390")]
    [InlineData(1280, 900, "desktop-1280")]
    public async Task The_desk_gives_money_back_for_a_paid_visit_and_for_a_cancelled_one(int width, int height, string size)
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.ClearBookingDataAsync(Slug);
        var suffix = Random.Shared.Next(1000, 9999).ToString(CultureInfo.InvariantCulture);
        var (paid, _, _) = await app.AddVisitAsync(tenantId, "Rita", "Refund" + suffix, -Duration.FromMinutes(20), deposit: 0m);
        var (cancelled, _, _) = await app.AddVisitAsync(tenantId, "Carla", "Cancel" + suffix, -Duration.FromMinutes(120), deposit: 0m);
        await app.SetVisitStatusAsync(tenantId, paid, AppointmentStatus.Arrived);
        await app.SetVisitStatusAsync(tenantId, cancelled, AppointmentStatus.Arrived);
        await app.InTenantAsync(tenantId, async services =>
        {
            var account = services.GetRequiredService<IClientAccountService>();
            await account.PayBillAsync(paid, PaymentMethod.CardAtSalonTerminal, [], null);
            await account.PayPartAsync(cancelled, 20m, PaymentMethod.Cash, null);
        });
        await app.SetVisitStatusAsync(tenantId, paid, AppointmentStatus.Completed);
        await app.SetVisitStatusAsync(tenantId, cancelled, AppointmentStatus.CancelledBySalon);

        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/payments/checkout/{paid}");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync($"**/admin/payments/checkout/{paid}");

        // 1. The form is folded away until it is asked for; more than was paid is refused in words.
        await Assertions.Expect(page.GetByTestId("refund-form")).ToBeHiddenAsync();
        await FillAsync(page, "50", "Unhappy with the length");
        await page.GetByTestId("refund-submit").ClickAsync();
        await Assertions.Expect(page.GetByTestId("error")).ToHaveTextAsync("Enter an amount above zero and no more than can still be given back for this visit.");
        await Assertions.Expect(page.GetByTestId("bill-refund")).ToHaveCountAsync(0);

        // 2. £15 back in cash: the bill lists it and stays paid.
        await FillAsync(page, "15", "Unhappy with the length");
        await Assertions.Expect(page.GetByTestId("refund-most")).ToHaveTextAsync("At most £45.00.");
        await CheckPageAsync(page, width, $"visit-refund-form-{size}.png");
        await page.GetByTestId("refund-submit").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("£15.00 given back has been recorded.");
        await Assertions.Expect(page.GetByTestId("bill-refund-method")).ToHaveTextAsync("Given back: Cash");
        await Assertions.Expect(page.GetByTestId("bill-refund-reason")).ToHaveTextAsync("Unhappy with the length");
        await Assertions.Expect(page.GetByTestId("bill-refund-amount")).ToHaveTextAsync("£15.00");
        await Assertions.Expect(page.GetByTestId("bill-outstanding")).ToHaveTextAsync("£0.00");
        await Assertions.Expect(page.GetByTestId("settled-reason")).ToHaveTextAsync("This bill is paid.");
        await CheckPageAsync(page, width, $"visit-refund-recorded-{size}.png");

        // 3. The receipt says what was paid in the end.
        await page.GetByTestId("receipt-link").ClickAsync();
        await page.ReachAsync($"**/admin/payments/receipt/{paid}");
        await Assertions.Expect(page.GetByTestId("receipt-net")).ToHaveTextAsync("£30.00");
        await CheckPageAsync(page, width, $"visit-refund-receipt-{size}.png");

        // 4. The cancelled visit says that the salon still has £20 of the client's, and leads to the bill.
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/payments/fees/{cancelled}");
        await Assertions.Expect(page.GetByTestId("fee-give-back")).ToContainTextAsync("£20.00 was paid for this visit and can still be given back.");
        await CheckPageAsync(page, width, $"visit-refund-fee-page-{size}.png");
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments/calendar/{cancelled}");
        await Assertions.Expect(page.GetByTestId("card-give-back")).ToBeVisibleAsync();
        await CheckPageAsync(page, width, $"visit-refund-card-{size}.png");
        await page.GetByTestId("card-give-back").GetByRole(AriaRole.Link).ClickAsync();
        await page.ReachAsync($"**/admin/payments/checkout/{cancelled}");
        await FillAsync(page, "20", "The salon had to cancel");
        await CheckPageAsync(page, width, $"visit-refund-cancelled-{size}.png");
        await page.GetByTestId("refund-submit").ClickAsync();
        await Assertions.Expect(page.GetByTestId("bill-refund-amount")).ToHaveTextAsync("£20.00");
        await Assertions.Expect(page.GetByTestId("refund-step")).ToHaveCountAsync(0);

        // 5. The till and the reports: £45 by card and £20 in cash came in, £35 in cash went back.
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/payments/cash-up");
        await Assertions.Expect(page.GetByTestId("total-Cash")).ToHaveTextAsync("−£15.00");
        await CheckPageAsync(page, width, $"visit-refund-till-{size}.png");
        await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/reports");
        await Assertions.Expect(page.GetByTestId("kind-VisitRefund")).ToHaveTextAsync("−£35.00");
        await CheckPageAsync(page, width, $"visit-refund-report-{size}.png");
    }

    private static async Task FillAsync(IPage page, string amount, string reason)
    {
        await page.GetByTestId("refund-open").ClickAsync();
        await page.GetByTestId("refund-amount").FillAsync(amount);
        await page.GetByTestId("refund-method").SelectOptionAsync("Cash");
        await page.GetByTestId("refund-reason").FillAsync(reason);
    }

    /// <summary>No sideways scroll, a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, int width, string screenshot)
    {
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}