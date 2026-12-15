using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Services.Identity;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Settings;

/// <summary>
/// The salon's own logo in the back office (ADR 0132, follow-up), in a browser on a phone (390) and at a desk (1280), in
/// the person's light look and in the dark one (ADR 0128): small at the top of the side menu and of the phone's top bar
/// in place of the platform's name, inside the bar's height, with a quiet light plate behind it in the dark only so a
/// dark logo on a clear background stays visible; at the top of the receipt, which prints on white. Without a logo the
/// name is back. The logo is a dark mark on a clear background, drawn by the browser itself: the hard case for the dark.
/// </summary>
public class SalonLogoBackOfficeE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "logo-office";
    private const string Name = "Logo Office";
    private const string Email = "owner@logo-office.example";
    private const string Password = "Logo-office-2026!";
    private const string Transparent = "rgba(0, 0, 0, 0)";

    /// <summary>The light look's page colour (stone-50), as the browser reports it.</summary>
    private const string LightPage = "oklch(0.985 0.001 106.423)";

    [Fact]
    public async Task The_logo_heads_the_menu_the_top_bar_and_the_receipt_in_light_and_dark_on_a_phone_and_at_a_desk()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, Name, [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Logo Office Owner", Role.Owner, Password);
        await app.InTenantAsync(tenantId, services => services.GetRequiredService<SalonDbContext>().SalonLogos.ExecuteDeleteAsync());
        var visit = await PaidVisitAsync(tenantId);

        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } });
            var page = await context.NewPageAsync();
            var root = app.TenantUrl(Slug);
            (await page.GotoAsync(root + "/account/login")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByLabel("Email").FillAsync(Email);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
            var styled = await StylesheetLoadedAsync(page);

            // No logo: the platform's name, as before.
            (await page.GetByTestId("brand-link").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe("Salon Platform");
            (await page.GetByTestId("menu-salon-logo").CountAsync()).ShouldBe(0);
            var barWithName = (await page.GetByRole(AriaRole.Banner).BoundingBoxAsync()).ShouldNotBeNull().Height;

            await SetLogoAsync(tenantId, await DarkLogoAsync(page, 480, 120));

            foreach (var look in new[] { Look.Light, Look.Dark })
            {
                await SetLookAsync(tenantId, look);
                var name = look == Look.Dark ? "dark" : "light";
                foreach (var width in new[] { 390, 1280 })
                {
                    await page.SetViewportSizeAsync(width, width < 640 ? 844 : 900);
                    var label = width < 640 ? "mobile" : "desktop";
                    (await page.GotoAsync(root + "/admin")).ShouldNotBeNull().Ok.ShouldBeTrue();
                    await WaitForPicturesAsync(page, "[data-testid=menu-salon-logo], [data-testid=bar-salon-logo]");

                    // The menu's link still leads to the dashboard and is named by the salon's name.
                    var brand = page.GetByTestId("brand-link");
                    (await brand.GetAttributeAsync("href")).ShouldBe("/admin");
                    (await page.GetByTestId("menu-salon-logo").GetAttributeAsync("alt")).ShouldBe(Name);
                    (await page.GetByTestId("bar-salon-logo").GetAttributeAsync("alt")).ShouldBe(Name);

                    if (styled)
                    {
                        var shown = width < 640 ? "bar-salon-logo" : "menu-salon-logo";
                        var logo = (await page.GetByTestId(shown).BoundingBoxAsync()).ShouldNotBeNull();
                        logo.Height.ShouldBeLessThanOrEqualTo(SalonLogoRules.MenuHeight + 0.5f, $"{name} {width}");
                        logo.Height.ShouldBeGreaterThan(0);
                        logo.Width.ShouldBeLessThanOrEqualTo(SalonLogoRules.MenuMaxWidth + 0.5f);
                        if (width < 640)
                        {
                            (await page.GetByRole(AriaRole.Banner).BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBe(barWithName, 0.5, "the top bar is as tall with the logo as with the name");
                        }

                        var plate = await PlateColourAsync(page, shown);
                        if (look == Look.Dark)
                        {
                            plate.ShouldNotBe(Transparent, "a quiet light plate keeps a dark logo visible in the dark");
                        }
                        else
                        {
                            plate.ShouldBe(Transparent, "the light look draws nothing behind the logo");
                        }
                    }

                    await CheckPageAsync(page, styled, width, $"admin-logo-{name}-{label}-{width}.png");

                    if (width < 640)
                    {
                        // The side menu is the drawer on a phone: its logo too.
                        await page.GetByTestId("open-menu").ClickAsync();
                        await Assertions.Expect(page.GetByTestId("menu-salon-logo")).ToBeInViewportAsync();
                        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
                        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"admin-logo-{name}-drawer-{label}-{width}.png") });
                    }

                    (await page.GotoAsync($"{root}/admin/payments/receipt/{visit}")).ShouldNotBeNull().Ok.ShouldBeTrue();
                    await WaitForPicturesAsync(page, "[data-testid=receipt-salon-logo]");
                    (await page.GetByTestId("receipt-salon").TextContentAsync()).ShouldBe(Name, "the name stays in words under the logo");
                    await CheckPageAsync(page, styled, width, $"receipt-logo-{name}-{label}-{width}.png");
                }
            }

            // Printed, even from the dark look, the receipt is on white with the logo at its top and no plate.
            await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Print });
            if (styled)
            {
                (await PlateColourAsync(page, "receipt-salon-logo")).ShouldBe(Transparent);
                // The first colour behind the receipt is the light look's (the dark layer is the screen's only).
                var behind = await page.EvaluateAsync<string>(
                    """
                    () => {
                        for (let e = document.querySelector('[data-testid=receipt]'); e; e = e.parentElement) {
                            const colour = getComputedStyle(e).backgroundColor;
                            if (colour !== 'rgba(0, 0, 0, 0)' && colour !== 'transparent') return colour;
                        }
                        return 'none';
                    }
                    """);
                behind.ShouldBeOneOf("rgb(255, 255, 255)", LightPage, "none");
            }

            (await page.GetByTestId("receipt-salon-logo").IsVisibleAsync()).ShouldBeTrue();
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "receipt-logo-print-desktop-1280.png"), FullPage = true });
            await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Screen });

            // Removed: the platform's name is back in the menu and the bar, and the top bar is as tall as before.
            await app.InTenantAsync(tenantId, services => services.GetRequiredService<SalonDbContext>().SalonLogos.ExecuteDeleteAsync());
            await SetLookAsync(tenantId, Look.Light);
            await page.SetViewportSizeAsync(390, 844);
            (await page.GotoAsync(root + "/admin")).ShouldNotBeNull().Ok.ShouldBeTrue();
            (await page.GetByTestId("brand-link").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe("Salon Platform");
            (await page.GetByTestId("bar-salon-logo").CountAsync()).ShouldBe(0);
            (await page.GetByRole(AriaRole.Banner).BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBe(barWithName, 0.5);
        }
        finally
        {
            await SetLookAsync(tenantId, Look.Light);
            await app.InTenantAsync(tenantId, services => services.GetRequiredService<SalonDbContext>().SalonLogos.ExecuteDeleteAsync());
        }
    }

    /// <summary>A visit that began twenty minutes ago, arrived and paid in cash: it has a receipt.</summary>
    private async Task<Guid> PaidVisitAsync(Guid tenantId)
    {
        var lastName = "Logo" + Random.Shared.Next(1000, 9999).ToString(CultureInfo.InvariantCulture);
        var (visit, _, _) = await app.AddVisitAsync(tenantId, "Rhea", lastName, -Duration.FromMinutes(20), deposit: 0m);
        await app.SetVisitStatusAsync(tenantId, visit, AppointmentStatus.Arrived);
        await app.InTenantAsync(tenantId, services => services.GetRequiredService<IClientAccountService>().PayBillAsync(visit, PaymentMethod.Cash, [], null));
        return visit;
    }

    private Task SetLogoAsync(Guid tenantId, byte[] png)
        => app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            (await services.GetRequiredService<ISalonLogoService>().SetAsync(png)).ShouldBe(SalonLogoOutcome.Saved);
            await transaction.CommitAsync();
        });

    private Task SetLookAsync(Guid tenantId, Look look)
        => app.InTenantAsync(tenantId, async services =>
        {
            var owner = (await services.GetRequiredService<IUserService>().FindByEmailAsync(Email)).ShouldNotBeNull();
            (await services.GetRequiredService<IOwnLookService>().SetAsync(owner.Id, look)).ShouldBeTrue();
        });

    /// <summary>The background of the plate around the logo with this test id.</summary>
    private static Task<string> PlateColourAsync(IPage page, string testId)
        => page.EvaluateAsync<string>("id => getComputedStyle(document.querySelector(`[data-testid=${id}]`).closest('.salon-logo-plate')).backgroundColor", testId);

    /// <summary>A dark mark and dark letters on a clear background, drawn by the browser as a PNG.</summary>
    private static async Task<byte[]> DarkLogoAsync(IPage page, int width, int height)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            ([width, height]) => {
                const canvas = document.createElement('canvas');
                canvas.width = width;
                canvas.height = height;
                const g = canvas.getContext('2d');
                g.fillStyle = '#1c1426';
                g.beginPath();
                g.arc(height / 2, height / 2, height * 0.4, 0, Math.PI * 2);
                g.fill();
                g.font = `bold ${Math.floor(height * 0.45)}px sans-serif`;
                g.textBaseline = 'middle';
                g.fillText('Logo Office', height * 1.1, height / 2);
                return canvas.toDataURL('image/png');
            }
            """,
            new object[] { width, height });
        dataUrl.ShouldStartWith("data:image/png;base64,");
        return Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
    }

    private static async Task WaitForPicturesAsync(IPage page, string selector)
        => await page.WaitForFunctionAsync(
            "selector => { const all = [...document.querySelectorAll(selector)]; return all.length > 0 && all.every(p => p.complete && p.naturalWidth > 0); }",
            selector);

    /// <summary>Nothing moving, no sideways scroll (when styled), a full-page screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, int width, string screenshot)
    {
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");
        if (styled)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width, screenshot);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(screenshot + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help} ({string.Join(", ", v.Nodes.Take(3).Select(n => n.Html))})")));
    }

    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}