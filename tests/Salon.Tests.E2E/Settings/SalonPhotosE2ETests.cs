using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Services.Settings;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Settings;

/// <summary>
/// Photos of the salon on a phone (ADR 0117): a client finds no gallery on "About us" while the salon has none; the
/// owner adds two photos with their descriptions on the "About us" tab; the client then sees them in that order, as a
/// row that scrolls sideways inside the page without the page itself scrolling sideways, each with its description as
/// alt text, and a tap opens the whole photo. Every page is captured for the PR and passes axe once nothing fades.
/// </summary>
public class SalonPhotosE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "gallery-studio";
    private const string Email = "gallery-owner@gallery-studio.example";
    private const string Password = "Gallery-walk-2026!";
    private const int Width = 390;
    private const int DesktopWidth = 1024;

    [Fact]
    public async Task The_owner_adds_two_photos_and_a_client_on_a_phone_sees_them_on_about_us()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Gallery Studio", [("Cut & blow-dry", 45, 45m)]);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Gallery Owner", Role.Owner, Password);
        await app.InTenantAsync(tenantId, async services =>
        {
            await services.GetRequiredService<SalonDbContext>().SalonPhotos.ExecuteDeleteAsync();
            await services.GetRequiredService<ISettingService>().SaveAsync(new AboutSettings { Intro = "A bright salon on the corner, with big windows." });
        });

        // A client first: no photos yet, so no gallery and no heading over nothing.
        await using var visitorContext = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
            IsMobile = true,
            HasTouch = true,
        });
        var visitor = await visitorContext.NewPageAsync();
        await visitor.GotoAsync(app.TenantUrl(Slug) + "/about");
        await visitor.ReachAsync("**/about");
        (await visitor.GetByTestId("about-photos").CountAsync()).ShouldBe(0);
        (await visitor.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Photos" }).CountAsync()).ShouldBe(0);
        await CheckPageAsync(visitor, "about-no-photos-mobile-390.png");

        // The owner signs in on the "About us" tab and adds two photos, one at a time.
        await using var ownerContext = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = 844 } });
        var owner = await ownerContext.NewPageAsync();
        await owner.GotoAsync(app.TenantUrl(Slug) + "/admin/settings/about-us");
        await owner.GetByLabel("Email").FillAsync(Email);
        await owner.GetByLabel("Password").FillAsync(Password);
        await owner.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await owner.ReachAsync("**/admin/settings/about-us");
        var photos = owner.GetByRole(AriaRole.Region, new PageGetByRoleOptions { Name = "Photos of the salon" });
        (await photos.GetByText("No photos yet.").CountAsync()).ShouldBe(1);

        await AddPhotoAsync(owner, await PictureAsync(owner, "#fde68a", "#f472b6"), "The reception desk with flowers");
        await AddPhotoAsync(owner, await PictureAsync(owner, "#bae6fd", "#6d28d9"), "Two styling chairs by the window");

        var descriptions = await photos.GetByTestId("salon-photo-description").AllTextContentsAsync();
        descriptions.ShouldBe(["The reception desk with flowers", "Two styling chairs by the window"]);
        (await photos.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Move up – The reception desk with flowers" }).IsDisabledAsync()).ShouldBeTrue("the first cannot go higher");
        (await photos.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Move down – The reception desk with flowers" }).IsEnabledAsync()).ShouldBeTrue();
        (await photos.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Remove – Two styling chairs by the window" }).IsEnabledAsync()).ShouldBeTrue();
        await WaitForPicturesAsync(owner, "[data-testid=salon-photo-thumb]");
        if (await StylesheetLoadedAsync(owner))
        {
            // The three buttons of a photo sit in one row across a phone, each a full touch target.
            var buttons = owner.GetByTestId("salon-photo-item").First.GetByRole(AriaRole.Button);
            var boxes = new List<LocatorBoundingBoxResult>();
            for (var i = 0; i < await buttons.CountAsync(); i++)
            {
                boxes.Add((await buttons.Nth(i).BoundingBoxAsync()).ShouldNotBeNull());
            }

            boxes.Count.ShouldBe(3);
            boxes.Select(box => box.Y).Distinct().Count().ShouldBe(1, "one row");
            boxes.ShouldAllBe(box => box.Height >= 44);
        }

        await CheckPageAsync(owner, "settings-about-us-photos-mobile-390.png");

        // The client again: the two photos in the owner's order, described, in a row of their own.
        await visitor.ReloadAsync();
        await visitor.ReachAsync("**/about");
        var gallery = visitor.GetByRole(AriaRole.Region, new PageGetByRoleOptions { Name = "Photos" });
        var images = gallery.GetByRole(AriaRole.Img);
        (await images.CountAsync()).ShouldBe(2);
        (await images.Nth(0).GetAttributeAsync("alt")).ShouldBe("The reception desk with flowers");
        (await images.Nth(1).GetAttributeAsync("alt")).ShouldBe("Two styling chairs by the window");
        (await images.Nth(0).GetAttributeAsync("loading")).ShouldBe("lazy");
        (await images.Nth(0).GetAttributeAsync("width")).ShouldBe("400");
        (await images.Nth(0).GetAttributeAsync("height")).ShouldBe("300");
        await WaitForPicturesAsync(visitor, "[data-testid=about-photo]");
        if (await StylesheetLoadedAsync(visitor))
        {
            // On a phone the row scrolls sideways and snaps; the next photo peeks in; the page itself does not move.
            var row = gallery.GetByRole(AriaRole.List);
            (await row.EvaluateAsync<bool>("e => e.scrollWidth > e.clientWidth")).ShouldBeTrue("two photos do not fit side by side on a phone");
            (await row.EvaluateAsync<string>("e => getComputedStyle(e).scrollSnapType")).ShouldStartWith("x");
            var first = (await images.Nth(0).BoundingBoxAsync()).ShouldNotBeNull();
            first.Width.ShouldBeGreaterThan(Width / 2, "a photo is large enough to see on a phone");
            first.Height.ShouldBe(first.Width * 3 / 4, 1, "landscape, the shape the markup promised");
            var second = (await images.Nth(1).BoundingBoxAsync()).ShouldNotBeNull();
            second.X.ShouldBeLessThan(Width, "the next photo peeks in");
        }

        await CheckPageAsync(visitor, "about-photos-mobile-390.png");

        // On a wide screen the same photos stand in a grid, side by side, and nothing scrolls sideways.
        await visitor.SetViewportSizeAsync(DesktopWidth, 900);
        if (await StylesheetLoadedAsync(visitor))
        {
            (await gallery.GetByRole(AriaRole.List).EvaluateAsync<string>("e => getComputedStyle(e).display")).ShouldBe("grid");
            var left = (await images.Nth(0).BoundingBoxAsync()).ShouldNotBeNull();
            var right = (await images.Nth(1).BoundingBoxAsync()).ShouldNotBeNull();
            right.Y.ShouldBe(left.Y, 0.5, "one row");
            (right.X + right.Width).ShouldBeLessThanOrEqualTo(DesktopWidth);
        }

        await CheckPageAsync(visitor, "about-photos-desktop-1024.png", DesktopWidth);
        await visitor.SetViewportSizeAsync(Width, 844);

        // A tap opens the whole photo in the same tab.
        var src = await images.Nth(0).GetAttributeAsync("src");
        await gallery.GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "The reception desk with flowers" }).TapAsync();
        await visitor.ReachAsync(url => url.EndsWith(src.ShouldNotBeNull(), StringComparison.Ordinal));
    }

    private static async Task AddPhotoAsync(IPage page, byte[] picture, string description)
    {
        await page.GetByLabel("Choose a photo").SetInputFilesAsync(new FilePayload { Name = "photo.jpg", MimeType = "image/jpeg", Buffer = picture });
        await page.GetByLabel("What the photo shows").FillAsync(description);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add photo" }).ClickAsync();
        // The post comes back to the same page, so wait for what it left there rather than for the address.
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Photo added." })).ToBeVisibleAsync();
        await page.GetByText(description, new PageGetByTextOptions { Exact = true }).WaitForAsync();
        await page.ReachAsync("**/admin/settings/about-us#salon-photos");
    }

    /// <summary>A small landscape JPEG made by the browser itself, so the walk needs no file on disk.</summary>
    private static async Task<byte[]> PictureAsync(IPage page, string from, string to)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            ([from, to]) => {
                const canvas = document.createElement('canvas');
                canvas.width = 400;
                canvas.height = 300;
                const g = canvas.getContext('2d');
                const fill = g.createLinearGradient(0, 0, 400, 300);
                fill.addColorStop(0, from);
                fill.addColorStop(1, to);
                g.fillStyle = fill;
                g.fillRect(0, 0, 400, 300);
                g.fillStyle = 'rgba(255, 255, 255, 0.7)';
                g.fillRect(60, 180, 280, 70);
                return canvas.toDataURL('image/jpeg', 0.85);
            }
            """,
            new[] { from, to });
        dataUrl.ShouldStartWith("data:image/jpeg;base64,");
        return Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
    }

    /// <summary>Waits until every picture matching <paramref name="selector"/> has arrived and been made into an image.</summary>
    private static async Task WaitForPicturesAsync(IPage page, string selector)
        => await page.WaitForFunctionAsync(
            "selector => { const all = [...document.querySelectorAll(selector)]; return all.length > 0 && all.every(p => p.complete && p.naturalWidth > 0); }",
            selector);

    /// <summary>Nothing fading (ADR 0092), no sideways scroll of the page (when styled), a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, string screenshot, int width = Width)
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

    /// <summary>True when a stylesheet resolved with rules in it (a 404 or an empty body parses to zero rules).</summary>
    private static Task<bool> StylesheetLoadedAsync(IPage page)
        => page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");
}
