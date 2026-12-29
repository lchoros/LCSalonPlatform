using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Messaging;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.ClientPortal;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Payments;

/// <summary>
/// A client asks for their deposit back (ADR 0173), on a phone and on a desktop: the owner sets two weeks, one client
/// cancels in time and is told the money comes back, another cancels late and asks for it. Then the desk works through its
/// list: one deposit goes back, the other is kept with a word to the client. Every page passes axe and
/// never scrolls sideways.
/// </summary>
public class MoneyBackE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Theory]
    [InlineData(390, 844, "mobile-390")]
    [InlineData(1280, 900, "desktop-1280")]
    public async Task The_owner_sets_two_weeks_and_clients_learn_what_happens_to_their_deposit(int width, int height, string size)
    {
        var (tenantId, digits) = await SalonAsync();
        var (inTime, _, _) = await app.AddVisitAsync(tenantId, "Ingrid", "Early" + digits, Duration.FromDays(25), 20m, $"early{digits}@example.com", "+4477001" + digits + "1");
        var (late, _, _) = await app.AddVisitAsync(tenantId, "Lena", "Late" + digits, Duration.FromDays(5), 20m, $"late{digits}@example.com", "+4477001" + digits + "2");
        await TakeDepositsAsync(tenantId, inTime, late);

        // 1. The owner thinks in days.
        await using var desk = await ContextAsync(width, height);
        var owner = await desk.NewPageAsync();
        await SignInAsync(owner, "/admin/settings/cancellation-policy");
        await owner.GetByTestId("FreeChange").FillAsync("14");
        await owner.GetByTestId("FreeChangeUnit").SelectOptionAsync("Days");
        await owner.GetByTestId("save-cancellation-policy").ClickAsync();
        await Assertions.Expect(owner.GetByTestId("flash")).ToBeVisibleAsync();
        await Assertions.Expect(owner.GetByTestId("FreeChange")).ToHaveValueAsync("14");
        await Assertions.Expect(owner.GetByTestId("FreeChangeUnit")).ToHaveValueAsync("Days");
        await CheckPageAsync(owner, width, $"money-back-settings-{size}.png");

        // 2. In time: the whole deposit is promised, before and after.
        await using var early = await ContextAsync(width, height);
        var page = await early.NewPageAsync();
        await OpenCancelAsync(page, tenantId, inTime);
        await Assertions.Expect(page.GetByTestId("money-back-before")).ToHaveTextAsync("You will get your £20.00 deposit back. The salon gives it back by hand, so it is not instant.");
        await Assertions.Expect(page.GetByTestId("ask-money-back")).ToHaveCountAsync(0);
        await CheckPageAsync(page, width, $"money-back-in-time-{size}.png");
        await page.GetByTestId("confirm-cancel").ClickAsync();
        await Assertions.Expect(page.GetByTestId("money-back-line")).ToContainTextAsync("The salon will give you £20.00 back.");
        await CheckPageAsync(page, width, $"money-back-in-time-done-{size}.png");

        // 3. Late: the salon decides, and the reason opens only when the client wants to ask.
        await using var latecomer = await ContextAsync(width, height);
        page = await latecomer.NewPageAsync();
        await OpenCancelAsync(page, tenantId, late);
        await Assertions.Expect(page.GetByTestId("money-back-before")).ToContainTextAsync("so the salon decides whether you get your £20.00 deposit back.");
        await Assertions.Expect(page.GetByTestId("money-back-reason")).ToBeHiddenAsync();
        await CheckPageAsync(page, width, $"money-back-late-{size}.png");
        await page.GetByTestId("ask-money-back").CheckAsync();
        await page.GetByTestId("money-back-reason").FillAsync("My flight home was moved");
        await CheckPageAsync(page, width, $"money-back-late-reason-{size}.png");
        await page.GetByTestId("confirm-cancel").ClickAsync();
        await Assertions.Expect(page.GetByTestId("money-back-line")).ToContainTextAsync("You asked for £20.00 back on ");
        await CheckPageAsync(page, width, $"money-back-late-done-{size}.png");

        // 4. Her own list keeps saying so.
        await page.GotoAsync(app.TenantUrl(Slug) + "/my-bookings");
        await Assertions.Expect(page.GetByTestId("portal-money-line")).ToContainTextAsync("You asked for £20.00 back on ");
        await CheckPageAsync(page, width, $"money-back-my-bookings-{size}.png");
    }

    [Theory]
    [InlineData(390, 844, "mobile-390")]
    [InlineData(1280, 900, "desktop-1280")]
    public async Task The_desk_works_through_the_money_to_give_back(int width, int height, string size)
    {
        var (tenantId, digits) = await SalonAsync();
        var address = $"late{digits}@example.com";
        var (inTime, _, _) = await app.AddVisitAsync(tenantId, "Ingrid", "Early" + digits, Duration.FromDays(25), 20m, $"early{digits}@example.com", "+4477002" + digits + "1");
        var (late, _, _) = await app.AddVisitAsync(tenantId, "Lena", "Late" + digits, Duration.FromDays(5), 20m, address, "+4477002" + digits + "2");
        await TakeDepositsAsync(tenantId, inTime, late);
        await app.InTenantAsync(tenantId, async services =>
        {
            await services.GetRequiredService<ISettingService>().SaveAsync(new CancellationPolicySettings { FreeChangeHours = 14 * 24 });
            var bookings = services.GetRequiredService<IBookingService>();
            await bookings.CancelAsync(inTime, byClient: true, null);
        });

        // 0. The late one phones: the desk says that the client asked, on the visit's card.
        await using var context = await ContextAsync(width, height);
        var page = await context.NewPageAsync();
        await SignInAsync(page, "/admin/appointments/calendar/" + late);
        await page.GetByTestId("confirm-cancel").Locator("summary").ClickAsync();
        await Assertions.Expect(page.GetByTestId("cancel-by-salon")).ToBeVisibleAsync();
        await CheckPageAsync(page, width, $"money-back-who-cancels-{size}.png");
        await page.GetByTestId("cancel-by-client").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToContainTextAsync("Cancelled by client");
        await page.GotoAsync(app.TenantUrl(Slug) + "/admin");
        await Assertions.Expect(page.GetByTestId("money-back-notice")).ToContainTextAsync("1 cancelled visit is waiting for money back.");
        await app.InTenantAsync(tenantId, services => services.GetRequiredService<IMoneyBackService>().AskAsync(late, "My flight home was moved to the same morning"));

        // 1. A slim line on the dashboard leads to the list.
        await page.ReloadAsync();
        await Assertions.Expect(page.GetByTestId("money-back-notice")).ToContainTextAsync("2 cancelled visits are waiting for money back.");
        await CheckPageAsync(page, width, $"money-back-dashboard-{size}.png");
        await page.GetByTestId("money-back-link").ClickAsync();
        await page.ReachAsync("**/admin/payments/money-back");
        await Assertions.Expect(page.GetByTestId("money-back-visit")).ToHaveCountAsync(2);
        await CheckPageAsync(page, width, $"money-back-list-{size}.png");

        // 2. The one that is due: one step to the deposit's own page, where it is recorded as before.
        await page.GetByTestId("money-back-visit").Filter(new LocatorFilterOptions { HasText = "Early" + digits }).GetByTestId("give-back").ClickAsync();
        await page.ReachAsync($"**/admin/payments/deposits/{inTime}");
        await page.GetByTestId("return-deposit-form").GetByTestId("return-method").SelectOptionAsync("Cash");
        await page.GetByTestId("return-deposit").ClickAsync();
        await page.GetByTestId("return-deposit-yes").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("The return of the deposit has been recorded.");
        await page.GotoAsync(app.TenantUrl(Slug) + "/admin/payments/money-back");
        await Assertions.Expect(page.GetByTestId("money-back-visit")).ToHaveCountAsync(1);

        // 3. The late one: the salon keeps it and tells the client why.
        await page.GetByTestId("keep").Locator("summary").ClickAsync();
        await page.GetByTestId("keep-note").FillAsync("We could not fill the time at such short notice.");
        await CheckPageAsync(page, width, $"money-back-keep-{size}.png");
        await page.GetByTestId("keep-yes").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("Saved. You are keeping the money for this visit.");
        await Assertions.Expect(page.GetByTestId("empty-state")).ToBeVisibleAsync();
        await CheckPageAsync(page, width, $"money-back-empty-{size}.png");
        await page.GotoAsync(app.TenantUrl(Slug) + "/admin");
        await Assertions.Expect(page.GetByTestId("dashboard")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("money-back-notice")).ToHaveCountAsync(0);

        // 4. The client reads it by email and on their own page.
        await app.DispatchEventsAsync();
        app.Emails.Messages.Last(m => m.To == address).TextBody.ShouldNotBeNull().ShouldContain("The salon says: We could not fill the time at such short notice.");
        await using var theirs = await ContextAsync(width, height);
        page = await theirs.NewPageAsync();
        await OpenCancelAsync(page, tenantId, late);
        await Assertions.Expect(page.GetByTestId("money-back")).ToContainTextAsync("The salon has decided to keep £20.00.");
        await CheckPageAsync(page, width, $"money-back-kept-{size}.png");

        // 5. The salon can word that email itself.
        page = await context.NewPageAsync();
        await page.GotoAsync(app.TenantUrl(Slug) + "/admin/settings/messages");
        await page.GetByTestId("edit-MoneyBack.Kept-Email").ClickAsync();
        await page.ReachAsync(url => url.Contains("MoneyBack.Kept", StringComparison.Ordinal));
        await CheckPageAsync(page, width, $"money-back-message-{size}.png");
    }

    private async Task<(Guid TenantId, string Digits)> SalonAsync()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.ClearBookingDataAsync(Slug);
        return (tenantId, Random.Shared.Next(10000, 99999).ToString(CultureInfo.InvariantCulture));
    }

    private Task TakeDepositsAsync(Guid tenantId, params Guid[] visits)
        => app.InTenantAsync(tenantId, async services =>
        {
            var account = services.GetRequiredService<IClientAccountService>();
            foreach (var visit in visits)
            {
                await account.RecordDepositAsync(visit, 20m, PaymentMethod.Cash, null);
            }
        });

    /// <summary>The visit's own link, opened by its client: signed in by the personal link from their email.</summary>
    private async Task OpenCancelAsync(IPage page, Guid tenantId, Guid visit)
    {
        var (link, token) = (string.Empty, string.Empty);
        await app.InTenantAsync(tenantId, async services =>
        {
            var row = await services.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().SingleAsync(a => a.Id == visit);
            token = row.PublicToken.ShouldNotBeNull();
            link = (await services.GetRequiredService<IClientAccessLinkService>().IssueForMessageAsync(row.ClientId, MessageChannel.Email)).ShouldNotBeNull();
        });
        await page.GotoAsync(app.TenantUrl(Slug) + new Uri(link).AbsolutePath);
        await page.ReachAsync(url => new Uri(url).AbsolutePath == "/my-bookings");
        await page.GotoAsync($"{app.TenantUrl(Slug)}/book/cancel/{token}");
    }

    private async Task SignInAsync(IPage page, string path)
    {
        await page.GotoAsync(app.TenantUrl(Slug) + path);
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**" + path);
    }

    private Task<IBrowserContext> ContextAsync(int width, int height)
        => app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce, Locale = "en-GB" });

    /// <summary>No sideways scroll, a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, int width, string screenshot)
    {
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}