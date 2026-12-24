using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// ADR 0154 on a 390 px phone: the link of a visit, opened where nobody is signed in, shows nothing about the visit. A
/// code emailed to the client opens it, and the client cancels. The link on another phone still opens nothing.
/// </summary>
public partial class VisitOwnerE2ETests(GetStartedAppFixture app) : IClassFixture<GetStartedAppFixture>
{
    private const string Slug = "studio-20";
    private const int Width = 390;

    [Fact]
    public async Task The_client_proves_the_visit_is_theirs_and_cancels_and_a_stranger_cannot()
    {
        await app.ClearBookingDataAsync(Slug);
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var address = $"sophie{suffix}@example.test";
        var (visit, _, _) = await app.AddVisitAsync(tenantId, "Sophie", "Owner" + suffix, Duration.FromDays(4), deposit: 0m, email: address, phoneE164: "+447700" + suffix);
        string? token = null;
        await app.InTenantAsync(tenantId, async services =>
            token = await services.GetRequiredService<SalonDbContext>().Appointments.Where(a => a.Id == visit).Select(a => a.PublicToken).SingleAsync());
        var link = $"{app.TenantUrl(Slug)}/v/{token.ShouldNotBeNull()}";
        try
        {
            await using (var stranger = await PhoneAsync())
            {
                var page = await stranger.NewPageAsync();
                await page.GotoAsync(link);
                await page.ReachAsync("**/book/mine/*");
                (await page.GetByTestId("owner-title").TextContentAsync()).ShouldBe("Confirm it's you");
                (await page.GetByTestId("owner-lead").TextContentAsync()).ShouldNotBeNull().ShouldContain("s•••@example.test");
                (await page.GetByText("Sophie").CountAsync()).ShouldBe(0);
                (await page.GetByTestId("confirm-cancel").CountAsync()).ShouldBe(0);
                await CaptureAsync(page, "book-owner-ask-mobile-390.png");
                app.Emails.Messages.ShouldNotContain(m => m.To == address, "opening the link sends nothing");
            }

            await using var phone = await PhoneAsync();
            var mine = await phone.NewPageAsync();
            await mine.GotoAsync(link);
            await mine.ReachAsync("**/book/mine/*");
            await mine.GetByTestId("owner-send").TapAsync();
            await mine.ReachAsync(url => CodePage().IsMatch(url));
            await CaptureAsync(mine, "book-owner-code-mobile-390.png");
            await mine.GetByTestId("code").FillAsync(SixDigits().Match(app.Emails.Messages.Last(m => m.To == address).TextBody!).Value);
            await mine.GetByTestId("submit-code").TapAsync();
            await mine.ReachAsync("**/book/cancel/*");
            await mine.GetByTestId("confirm-cancel").TapAsync();
            await Assertions.Expect(mine.GetByTestId("cancel-result")).ToHaveTextAsync("Your appointment has been cancelled.");
        }
        finally
        {
            await app.ClearBookingDataAsync(Slug);
        }
    }

    private Task<IBrowserContext> PhoneAsync() => app.Browser.NewContextAsync(new BrowserNewContextOptions
    {
        ViewportSize = new ViewportSize { Width = Width, Height = 844 },
        IsMobile = true,
        HasTouch = true,
    });

    /// <summary>Full-page screenshot, no horizontal scroll (when the stylesheet is present), axe clean.</summary>
    private static async Task CaptureAsync(IPage page, string fileName)
    {
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width, fileName);
        }

        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        Directory.CreateDirectory(KestrelAppFixture.ScreenshotDirectory);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, fileName), FullPage = true });
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();

    [GeneratedRegex(@"/book/mine/[^/]+/[0-9a-f-]{36}\?")]
    private static partial Regex CodePage();
}