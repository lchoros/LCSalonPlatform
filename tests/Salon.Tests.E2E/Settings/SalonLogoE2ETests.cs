using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Settings;

/// <summary>
/// The salon's own logo (ADR 0132) in a browser, on a phone (390) and at a desk (1280): the owner uploads it on the Look
/// tab, and a client on <c>/book</c> sees it at the top in place of the name, inside the header's height, the menu still
/// on one line and the page not scrolling sideways; a very wide and a tall logo both stay inside the box; a large logo on
/// a clear background is made smaller in the browser and stays clear; "Remove logo" asks first, then the name is text
/// again. The pictures are drawn by the browser itself, so no file is needed.
/// </summary>
public class SalonLogoE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "logo-studio";
    private const string Name = "Logo Studio";
    private const string Email = "owner@logo-studio.example";
    private const string Password = "Logo-walk-2026!";
    private const int Phone = 390;
    private const int Desk = 1280;

    [Fact]
    public async Task The_owner_uploads_a_logo_and_a_client_sees_it_in_the_header_on_a_phone_and_at_a_desk_then_it_is_removed()
    {
        var tenantId = await PrepareAsync();

        // A client first, to know the header's height with the name as text.
        await using var visitorContext = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Phone, Height = 844 } });
        var visitor = await visitorContext.NewPageAsync();
        await visitor.GotoAsync(app.TenantUrl(Slug) + "/book");
        await visitor.ReachAsync("**/book");
        (await visitor.GetByTestId("header-salon-name").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe(Name);
        var styled = await StylesheetLoadedAsync(visitor);
        var headerWithName = (await visitor.GetByRole(AriaRole.Banner).BoundingBoxAsync()).ShouldNotBeNull().Height;

        var owner = await SignInAsync();
        var section = owner.GetByRole(AriaRole.Region, new PageGetByRoleOptions { Name = "Logo" });
        (await section.GetByText("No logo yet.").CountAsync()).ShouldBe(1);
        (await owner.GetByText("SVG files are not accepted.").First.IsVisibleAsync()).ShouldBeTrue("the limits are said before a file is picked");
        await CheckPageAsync(owner, "settings-look-logo-none-mobile-390.png", Phone);

        // A 480 × 120 logo with a clear background, drawn by the browser.
        await UploadAsync(owner, await LogoAsync(owner, 480, 120), "logo.png");
        await Assertions.Expect(section.GetByTestId("salon-logo-current")).ToHaveAttributeAsync("alt", Name);
        await WaitForPicturesAsync(owner, "[data-testid=salon-logo-current]");
        await CheckPageAsync(owner, "settings-look-logo-mobile-390.png", Phone);

        // The client sees it on a phone: the same link, the name as its alt text, the header no taller, the menu on one line.
        await visitor.ReloadAsync();
        await visitor.ReachAsync("**/book");
        var logo = visitor.GetByTestId("header-salon-logo");
        (await logo.GetAttributeAsync("alt")).ShouldBe(Name);
        (await visitor.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = Name, Exact = true }).GetAttributeAsync("href")).ShouldBe("/");
        await WaitForPicturesAsync(visitor, "[data-testid=header-salon-logo]");
        await CheckHeaderAsync(visitor, styled, headerWithName, Phone, 160);
        await CheckPageAsync(visitor, "book-logo-mobile-390.png", Phone);

        // At a desk the same logo, at most 240 wide.
        await visitor.SetViewportSizeAsync(Desk, 900);
        await CheckHeaderAsync(visitor, styled, null, Desk, 240);
        await CheckPageAsync(visitor, "book-logo-desktop-1280.png", Desk);
        await visitor.SetViewportSizeAsync(Phone, 844);

        // A very wide logo and a tall one each stay inside the box, at both widths.
        foreach (var (width, height, file) in new[] { (1200, 120, "wide"), (300, 600, "tall") })
        {
            await UploadAsync(owner, await LogoAsync(owner, width, height), file + ".png");
            await visitor.ReloadAsync();
            await visitor.ReachAsync("**/book");
            await WaitForPicturesAsync(visitor, "[data-testid=header-salon-logo]");
            await CheckHeaderAsync(visitor, styled, headerWithName, Phone, 160);
            await CheckPageAsync(visitor, $"book-logo-{file}-mobile-390.png", Phone);
            await visitor.SetViewportSizeAsync(Desk, 900);
            await CheckHeaderAsync(visitor, styled, null, Desk, 240);
            await CheckPageAsync(visitor, $"book-logo-{file}-desktop-1280.png", Desk);
            await visitor.SetViewportSizeAsync(Phone, 844);
        }

        // "Remove logo" asks first; a second press keeps it; "Yes" removes it and the name is text again.
        var remove = section.GetByTestId("salon-logo-remove");
        var yes = section.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Yes, remove the logo" });
        (await yes.CountAsync()).ShouldBe(0, "the question is closed until asked");
        await remove.ClickAsync();
        await Assertions.Expect(yes).ToBeVisibleAsync();
        (await section.GetByText("Remove the logo?").IsVisibleAsync()).ShouldBeTrue();
        await CheckPageAsync(owner, "settings-look-logo-remove-mobile-390.png", Phone);
        await remove.ClickAsync();
        await Assertions.Expect(yes).ToBeHiddenAsync();
        (await LogoCountAsync(tenantId)).ShouldBe(1, "kept: nothing was removed");
        await remove.ClickAsync();
        await yes.ClickAsync();
        await Assertions.Expect(owner.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Logo removed." })).ToBeVisibleAsync();
        (await LogoCountAsync(tenantId)).ShouldBe(0);

        await visitor.ReloadAsync();
        await visitor.ReachAsync("**/book");
        (await visitor.GetByTestId("header-salon-logo").CountAsync()).ShouldBe(0);
        (await visitor.GetByTestId("header-salon-name").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe(Name);
        (await visitor.GetByRole(AriaRole.Banner).BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBe(headerWithName, 0.5);
    }

    [Fact]
    public async Task A_large_logo_on_a_clear_background_is_made_smaller_in_the_browser_and_stays_clear()
    {
        var tenantId = await PrepareAsync();
        var owner = await SignInAsync();
        var input = owner.GetByLabel("Choose a logo");

        // Seeded noise on the right, nothing on the left: too large to send, and see-through where it is empty.
        var large = await LogoAsync(owner, 2400, 600, noise: true);
        large.Length.ShouldBeGreaterThan(PictureRules.MaxBytes, "the test logo must be over the cap to prove anything");
        await owner.WaitForFunctionAsync("() => document.readyState === 'complete'");
        await input.SetInputFilesAsync(new FilePayload { Name = "big-logo.png", MimeType = "image/png", Buffer = large });
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "shrunk");
        var chosen = await input.EvaluateAsync<string[]>("e => [e.files[0].name, e.files[0].type]");
        chosen[1].ShouldBeOneOf("image/png", "image/webp");
        await owner.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload logo" }).ClickAsync();
        await Assertions.Expect(owner.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Logo saved." })).ToBeVisibleAsync();

        SalonLogo? stored = null;
        await app.InTenantAsync(tenantId, async services => stored = await services.GetRequiredService<SalonDbContext>().SalonLogos.AsNoTracking().SingleAsync());
        stored.ShouldNotBeNull().ContentType.ShouldBeOneOf(PictureRules.Png, PictureRules.WebP);
        stored.Bytes.Length.ShouldBeLessThanOrEqualTo(PictureRules.MaxBytes);
        Math.Max(stored.Width, stored.Height).ShouldBeLessThanOrEqualTo(PictureRules.LogoLongestSide);
        stored.Width.ShouldBeGreaterThan(stored.Height, "a wide logo stays wide");

        // The browser reads the stored logo back: the left is still clear, the right is not.
        await WaitForPicturesAsync(owner, "[data-testid=salon-logo-current]");
        var alphas = await owner.EvaluateAsync<int[]>(
            """
            async () => {
                const image = new Image();
                image.src = document.querySelector('[data-testid=salon-logo-current]').src;
                await image.decode();
                const canvas = document.createElement('canvas');
                canvas.width = image.naturalWidth;
                canvas.height = image.naturalHeight;
                const g = canvas.getContext('2d');
                g.drawImage(image, 0, 0);
                const at = (x, y) => g.getImageData(Math.floor(x * canvas.width), Math.floor(y * canvas.height), 1, 1).data[3];
                return [at(0.1, 0.5), at(0.8, 0.5)];
            }
            """);
        alphas[0].ShouldBe(0, "a clear part is not laid on white or black");
        alphas[1].ShouldBe(255);
    }

    private async Task<Guid> PrepareAsync()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, Name, [("Cut & blow-dry", 45, 45m)]);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Logo Owner", Role.Owner, Password);
        await app.InTenantAsync(tenantId, services => services.GetRequiredService<SalonDbContext>().SalonLogos.ExecuteDeleteAsync());
        return tenantId;
    }

    private async Task<IPage> SignInAsync()
    {
        var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Phone, Height = 844 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.TenantUrl(Slug) + "/admin/settings/look");
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/settings/look");
        return page;
    }

    private async Task<int> LogoCountAsync(Guid tenantId)
    {
        var count = 0;
        await app.InTenantAsync(tenantId, async services => count = await services.GetRequiredService<SalonDbContext>().SalonLogos.CountAsync());
        return count;
    }

    private static async Task UploadAsync(IPage page, byte[] logo, string name)
    {
        await page.WaitForFunctionAsync("() => document.readyState === 'complete'");
        await page.GetByLabel("Choose a logo").SetInputFilesAsync(new FilePayload { Name = name, MimeType = "image/png", Buffer = logo });
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload logo" }).ClickAsync();
        // The post comes back to the same page, so wait for what it left there rather than for the address.
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Logo saved." })).ToBeVisibleAsync();
        await page.ReachAsync("**/admin/settings/look#salon-logo");
    }

    /// <summary>
    /// The logo inside the header: no taller than 40, no wider than <paramref name="widest"/>, inside the header's link,
    /// the header as tall as with the name (when known), the menu's links in one row, and no sideways scroll.
    /// </summary>
    private static async Task CheckHeaderAsync(IPage page, bool styled, float? headerWithName, int width, int widest)
    {
        if (!styled)
        {
            return;
        }

        var logo = (await page.GetByTestId("header-salon-logo").BoundingBoxAsync()).ShouldNotBeNull();
        var link = (await page.GetByTestId("header-salon-name").BoundingBoxAsync()).ShouldNotBeNull();
        var header = (await page.GetByRole(AriaRole.Banner).BoundingBoxAsync()).ShouldNotBeNull();
        logo.Height.ShouldBeLessThanOrEqualTo(SalonLogoRules.ShownHeight + 0.5f);
        logo.Height.ShouldBeGreaterThan(0);
        logo.Width.ShouldBeLessThanOrEqualTo(widest + 0.5f);
        logo.Y.ShouldBeGreaterThanOrEqualTo(link.Y - 0.5f);
        (logo.Y + logo.Height).ShouldBeLessThanOrEqualTo(link.Y + link.Height + 0.5f);
        (logo.X + logo.Width).ShouldBeLessThanOrEqualTo(width);
        (header.Y + header.Height).ShouldBeGreaterThanOrEqualTo(link.Y + link.Height);
        if (headerWithName is { } before)
        {
            header.Height.ShouldBe(before, 0.5, "the header is as tall with the logo as with the name");
        }

        var links = page.GetByTestId("public-menu").GetByRole(AriaRole.Link);
        var rows = new HashSet<double>();
        for (var i = 0; i < await links.CountAsync(); i++)
        {
            rows.Add(Math.Round((await links.Nth(i).BoundingBoxAsync()).ShouldNotBeNull().Y));
        }

        rows.Count.ShouldBe(1, "the menu stays on one line");
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
    }

    /// <summary>
    /// A logo drawn by the browser as a PNG: clear on its left third, a coloured mark with a word on the rest; with
    /// <paramref name="noise"/> the mark is seeded noise so that it does not compress.
    /// </summary>
    private static async Task<byte[]> LogoAsync(IPage page, int width, int height, bool noise = false)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            ([width, height, noise]) => {
                const canvas = document.createElement('canvas');
                canvas.width = width;
                canvas.height = height;
                const g = canvas.getContext('2d');
                const left = Math.floor(width / 3);
                const fill = g.createLinearGradient(left, 0, width, height);
                fill.addColorStop(0, '#5b3fe0');
                fill.addColorStop(1, '#f472b6');
                g.fillStyle = fill;
                g.fillRect(left, 0, width - left, height);
                g.fillStyle = '#ffffff';
                g.font = `bold ${Math.floor(Math.min(height, width / 4) * 0.5)}px sans-serif`;
                g.textBaseline = 'middle';
                g.fillText('LS', left + 8, height / 2);
                if (noise) {
                    const image = g.getImageData(left, 0, width - left, height);
                    const d = image.data;
                    let seed = 132;
                    for (let i = 0; i < d.length; i += 4) {
                        seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                        d[i] = seed & 0xff; d[i + 1] = (seed >> 8) & 0xff; d[i + 2] = (seed >> 16) & 0xff; d[i + 3] = 255;
                    }
                    g.putImageData(image, left, 0);
                }
                return canvas.toDataURL('image/png');
            }
            """,
            new object[] { width, height, noise });
        dataUrl.ShouldStartWith("data:image/png;base64,");
        return Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
    }

    private static async Task WaitForPicturesAsync(IPage page, string selector)
        => await page.WaitForFunctionAsync(
            "selector => { const all = [...document.querySelectorAll(selector)]; return all.length > 0 && all.every(p => p.complete && p.naturalWidth > 0); }",
            selector);

    /// <summary>Nothing fading (ADR 0092), no sideways scroll (when styled), a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, string screenshot, int width)
    {
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");
        if (await StylesheetLoadedAsync(page))
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(screenshot + ": " + string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }

    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}