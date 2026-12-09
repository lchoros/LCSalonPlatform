using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Services.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>
/// The letter tiles of the public service list with a little texture (ADR 0133): on a phone and a wide screen, in the
/// default purple and in the sage a salon may pick, a list that mixes two pictures with letter tiles shows every letter
/// on a soft fade of the salon's own colour, the same variation for every row of a category, the pictures untouched
/// and every tile the same 32 px circle. Each page is captured for the owner, passes axe and never scrolls sideways.
/// </summary>
public class ServiceTintE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const int Phone = 390;
    private const int Wide = 1280;

    /// <summary>Close to the pilot salon's own list: Hair's three subcategories, then Brows, Eyelashes, Waxing and Beauty.</summary>
    private static readonly List<(string Category, string Name, string? VariantGroup, string? VariantLabel, int Minutes, decimal Price)> Catalogue =
    [
        ("Hair > Kids", "Boy's haircut", null, null, 20, 9m),
        ("Hair > Kids", "Girl's haircut", null, null, 30, 17m),
        ("Hair > Men", "Haircut scissors", null, null, 30, 16m),
        ("Hair > Men", "Haircut clipper", null, null, 15, 8m),
        ("Hair > Men", "Beard trim", null, null, 15, 8m),
        ("Hair > Women", "Cut, wash & blow-dry", null, null, 60, 38m),
        ("Hair > Women", "Blow-dry", null, null, 30, 20m),
        ("Hair > Women", "Full colour" + ServiceRules.VariantSeparator + "Medium hair", "Full colour", "Medium hair", 120, 65m),
        ("Hair > Women", "Full colour" + ServiceRules.VariantSeparator + "Long hair", "Full colour", "Long hair", 150, 85m),
        ("Hair > Women", "Toner", null, null, 60, 38m),
        ("Hair > Women", "Olaplex", null, null, 30, 20m),
        ("Brows", "Brow henna & shape", null, null, 30, 22m),
        ("Brows", "Brow lamination", null, null, 45, 35m),
        ("Brows", "Brow wax", null, null, 15, 10m),
        ("Eyelashes", "Lash lift", null, null, 45, 40m),
        ("Eyelashes", "Lash tint", null, null, 15, 12m),
        ("Waxing", "Half leg wax", null, null, 30, 20m),
        ("Waxing", "Underarm wax", null, null, 15, 10m),
        ("Beauty", "Facial", null, null, 60, 45m),
        ("Beauty", "Manicure", null, null, 45, 25m),
    ];

    [Fact]
    public async Task The_letter_tiles_wear_the_salons_colour_by_category_beside_real_pictures_on_a_phone_and_a_wide_screen()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.SetCatalogueAsync(tenantId, Catalogue);
        try
        {
            await using (var phone = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Phone, Height = 844 }, DeviceScaleFactor = 2, IsMobile = true, HasTouch = true }))
            {
                var page = await phone.NewPageAsync();
                await GiveSomeServicesPicturesAndWordsAsync(page, tenantId);

                // 1. The whole list in purple: letters on soft fades, the pictures as they were, the rows unmoved.
                (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
                var styled = await StylesheetLoadedAsync(page);
                await ExpectTilesAsync(page, styled);
                var purpleInk = await InkAsync(page);
                await CheckPageAsync(page, styled, Phone, "book-tints-purple-mobile-390.png");
                await CloseUpAsync(page, "book-tints-purple-closeup-390.png");
                (await page.GotoAsync(app.TenantUrl(Slug) + "/book?page=2")).ShouldNotBeNull().Ok.ShouldBeTrue();
                await ExpectTilesAsync(page, styled);
                await CloseUpAsync(page, "book-tints-purple-closeup-page-2-390.png");
                (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();

                // 2. A category of several services under its subcategories' headings.
                await page.GetByTestId("filter-tile").Filter(new LocatorFilterOptions { HasText = "Hair" }).ClickAsync();
                await page.ReachAsync("**/book?category=*");
                await ExpectTilesAsync(page, styled);
                await CheckPageAsync(page, styled, Phone, "book-tints-hair-mobile-390.png");

                // 3. The "More" sheet of a service without a picture.
                await page.GetByTestId("service-about").First.TapAsync();
                await page.WaitForFunctionAsync("() => [...document.querySelectorAll('[data-testid=service-sheet]')].some(s => getComputedStyle(s).opacity === '1')");
                await CheckPageAsync(page, styled, Phone, "book-tints-sheet-mobile-390.png");

                // 4. The salon picks the calm green: the same variations, now in its shades.
                await UseButtonColourAsync(tenantId, "sage");
                (await page.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
                await ExpectTilesAsync(page, styled);
                if (styled)
                {
                    (await InkAsync(page)).ShouldNotBe(purpleInk, "the letters follow the salon's colour");
                }

                await CheckPageAsync(page, styled, Phone, "book-tints-sage-mobile-390.png");
                await CloseUpAsync(page, "book-tints-sage-closeup-390.png");
            }

            await using var wide = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Wide, Height = 900 } });
            var desk = await wide.NewPageAsync();
            (await desk.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
            var wideStyled = await StylesheetLoadedAsync(desk);
            await ExpectTilesAsync(desk, wideStyled);
            await CheckPageAsync(desk, wideStyled, Wide, "book-tints-sage-desktop-1280.png");

            await UseButtonColourAsync(tenantId, ButtonColours.Default);
            (await desk.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await ExpectTilesAsync(desk, wideStyled);
            await CheckPageAsync(desk, wideStyled, Wide, "book-tints-purple-desktop-1280.png");
        }
        finally
        {
            await app.UseDefaultSettingsAsync(tenantId);
            await app.RemoveCategoriesAsync(tenantId);
        }
    }

    /// <summary>
    /// Every letter tile carries a variation and the rows of one subcategory share it; a picture carries none; when
    /// styled, every tile (letter or picture) is the same 32 px circle and a letter sits on a fade.
    /// </summary>
    private static async Task ExpectTilesAsync(IPage page, bool styled)
    {
        var letters = page.Locator("span.service-dot");
        (await letters.CountAsync()).ShouldBeGreaterThan(0);
        foreach (var tint in await letters.EvaluateAllAsync<string?[]>("tiles => tiles.map(t => t.dataset.tint ?? null)"))
        {
            tint.ShouldNotBeNull().ShouldBeOneOf("1", "2", "3", "4");
        }

        (await page.Locator("img.service-dot[data-tint]").CountAsync()).ShouldBe(0, "a picture is untouched");
        var byRow = await page.EvaluateAsync<string[]>(
            """
            () => [...document.querySelectorAll('[data-testid=service-group]')]
                .filter(g => g.querySelector('[data-testid=service-subheading]'))
                .map(g => [...new Set([...g.querySelectorAll('span.service-dot')].map(t => t.dataset.tint))].join(','))
            """);
        byRow.ShouldAllBe(tints => !tints.Contains(','), "the rows under one heading share one variation");

        if (styled)
        {
            var sizes = await page.Locator(".service-rows .service-dot").EvaluateAllAsync<double[][]>("tiles => tiles.map(t => { const r = t.getBoundingClientRect(); return [r.width, r.height]; })");
            sizes.ShouldAllBe(size => Math.Abs(size[0] - 32) < 0.5 && Math.Abs(size[1] - 32) < 0.5, "letters and pictures are the same 32 px circle as before");
            (await letters.First.EvaluateAsync<string>("t => getComputedStyle(t).backgroundImage")).ShouldContain("linear-gradient");
        }
    }

    /// <summary>The colour of the first letter, as the browser draws it.</summary>
    private static Task<string> InkAsync(IPage page) => page.Locator("span.service-dot").First.EvaluateAsync<string>("t => getComputedStyle(t).color");

    /// <summary>Two services get a picture drawn by the browser (a warm one and a cool one); two get a few words for "More".</summary>
    private async Task GiveSomeServicesPicturesAndWordsAsync(IPage page, Guid tenantId)
    {
        var warm = await PictureAsync(page, "#f6d5c4", "#b0705a");
        var cool = await PictureAsync(page, "#d6e6ee", "#56788c");
        await app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            var all = await db.Services.ToListAsync();
            var now = SystemClock.Instance.GetCurrentInstant();
            db.ServicePhotos.Add(new ServicePhoto { ServiceId = all.Single(s => s.Name == "Blow-dry").Id, ContentType = "image/png", Bytes = warm, UpdatedAt = now });
            db.ServicePhotos.Add(new ServicePhoto { ServiceId = all.Single(s => s.Name == "Brow lamination").Id, ContentType = "image/png", Bytes = cool, UpdatedAt = now });
            all.Single(s => s.Name == "Cut, wash & blow-dry").Description = "A consultation, a wash with a scalp massage, a precision cut to suit your face and hair type, and a blow-dry to finish.";
            all.Single(s => s.Name == "Haircut scissors").Description = "A cut with scissors only, finished with a wash.";
            await db.SaveChangesAsync();
        });
    }

    private async Task UseButtonColourAsync(Guid tenantId, string colour)
        => await app.InTenantAsync(tenantId, services => services.GetRequiredService<ISettingService>().SaveAsync(new LookSettings { ButtonColour = colour }));

    /// <summary>A small PNG drawn by the browser: a soft fade with a round shape in it, so it reads as a picture.</summary>
    private static async Task<byte[]> PictureAsync(IPage page, string from, string to)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            ([from, to]) => {
                const side = 96;
                const canvas = document.createElement('canvas');
                canvas.width = side;
                canvas.height = side;
                const g = canvas.getContext('2d');
                const fill = g.createLinearGradient(0, 0, side, side);
                fill.addColorStop(0, from);
                fill.addColorStop(1, to);
                g.fillStyle = fill;
                g.fillRect(0, 0, side, side);
                g.fillStyle = 'rgba(255,255,255,0.35)';
                g.beginPath();
                g.arc(side * 0.62, side * 0.4, side / 4, 0, Math.PI * 2);
                g.fill();
                return canvas.toDataURL('image/png');
            }
            """,
            new object[] { from, to });
        dataUrl.ShouldStartWith("data:image/png;base64,");
        return Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
    }

    /// <summary>No sideways scroll (when styled), a screenshot for the owner and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, int width, string screenshot)
    {
        if (styled)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(screenshot + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    /// <summary>The list's first rows alone, at the phone's double scale, so the tiles can be judged by eye.</summary>
    private static async Task CloseUpAsync(IPage page, string screenshot)
        => await page.Locator("[data-testid=service-list]").First.ScreenshotAsync(new LocatorScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot) });

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}