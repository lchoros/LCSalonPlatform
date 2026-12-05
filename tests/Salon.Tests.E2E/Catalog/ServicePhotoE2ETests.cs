using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Catalog;

/// <summary>
/// The picture of a service on a phone (ADR 0100): the owner opens a service from the admin list, uploads a small
/// JPEG and sees it on the page and beside the name on the list; a client on the public booking page then finds it as
/// the round thumbnail of that service's row, the same size as the letter of the service without one, and larger in
/// its "More" sheet. Each page is captured for the PR, passes axe and never scrolls sideways.
/// </summary>
public class ServicePhotoE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";
    private const int Width = 390;
    private const int Side = 96;

    [Fact]
    public async Task The_owner_uploads_a_picture_for_a_service_and_a_client_sees_it_on_the_list_on_a_phone()
    {
        // "Cut & blow-dry" carries a description in the fixture, so its row has a "More" sheet.
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m), ("Beard trim", 20, 15m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
        });
        var page = await context.NewPageAsync();

        // The owner signs in and opens the service from the list.
        (await page.GotoAsync(app.TenantUrl(Slug) + "/admin/services")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/services");
        var styled = await StylesheetLoadedAsync(page);
        (await page.GetByTestId("service-thumb").CountAsync()).ShouldBe(0, "no service has a picture yet");
        var cut = page.GetByTestId("service-card").Filter(new LocatorFilterOptions { HasText = "Cut & blow-dry" });
        await cut.GetByTestId("edit-service").ClickAsync();
        await page.ReachAsync("**/admin/services/*");

        // The service page: the letter, a file picker and no "remove" while there is nothing to remove.
        var photo = page.GetByTestId("service-photo");
        (await photo.Locator("[data-avatar=letter]").TextContentAsync()).ShouldBe("C");
        (await page.GetByTestId("service-photo-remove").CountAsync()).ShouldBe(0);
        await page.GetByTestId("service-photo-file").SetInputFilesAsync(new FilePayload { Name = "cut.jpg", MimeType = "image/jpeg", Buffer = await PictureAsync(page) });
        await page.GetByTestId("service-photo-upload").ClickAsync();

        // The post comes back to the same address, so wait for what it left there.
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("Picture saved.");
        await ExpectPictureAsync(page, "[data-testid=service-photo] img[data-avatar=photo]");
        (await photo.Locator("img[data-avatar=photo]").GetAttributeAsync("alt")).ShouldBe(string.Empty, "decorative: the name is beside it");
        await CheckPageAsync(page, styled, "service-photo-upload", "service-photo-edit-mobile-390.png");

        // The admin list shows it beside the name of that service only.
        (await page.GotoAsync(app.TenantUrl(Slug) + "/admin/services")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await ExpectPictureAsync(page, "[data-testid=service-thumb]");
        (await page.GetByTestId("service-thumb").CountAsync()).ShouldBe(1);
        (await cut.GetByTestId("service-thumb").CountAsync()).ShouldBe(1);

        // A client, not signed in, on the list of services.
        await using var visitorContext = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = Width, Height = 844 },
            IsMobile = true,
            HasTouch = true,
        });
        var visitor = await visitorContext.NewPageAsync();
        (await visitor.GotoAsync(app.TenantUrl(Slug) + "/book")).ShouldNotBeNull().Ok.ShouldBeTrue();
        var rows = visitor.GetByTestId("book-service");
        (await rows.CountAsync()).ShouldBe(2);
        var cutRow = rows.Filter(new LocatorFilterOptions { HasText = "Cut & blow-dry" });
        var beardRow = rows.Filter(new LocatorFilterOptions { HasText = "Beard trim" });
        await ExpectPictureAsync(visitor, "[data-testid=book-service] img[data-testid=service-row-photo]");
        var thumbnail = cutRow.GetByTestId("service-row-photo");
        (await thumbnail.GetAttributeAsync("alt")).ShouldBe(string.Empty, "the name is beside it");
        (await thumbnail.GetAttributeAsync("loading")).ShouldBe("lazy");
        (await beardRow.Locator("img").CountAsync()).ShouldBe(0, "a service without a picture keeps its letter");
        (await beardRow.Locator(".service-dot").TextContentAsync()).ShouldBe("B");
        var visitorStyled = await StylesheetLoadedAsync(visitor);
        if (visitorStyled)
        {
            // The picture takes the letter's place exactly: the same round circle, the picture cropped to fill it.
            var picture = (await thumbnail.BoundingBoxAsync()).ShouldNotBeNull();
            var letter = (await beardRow.Locator(".service-dot").BoundingBoxAsync()).ShouldNotBeNull();
            picture.Width.ShouldBe(letter.Width, 0.5);
            picture.Height.ShouldBe(letter.Height, 0.5);
            picture.Width.ShouldBe(32, 0.5);
            (await thumbnail.EvaluateAsync<string>("e => getComputedStyle(e).objectFit")).ShouldBe("cover");
            (await thumbnail.EvaluateAsync<bool>("e => parseFloat(getComputedStyle(e).borderTopLeftRadius) >= e.getBoundingClientRect().width / 2")).ShouldBeTrue("round");
        }

        await CheckPageAsync(visitor, visitorStyled, null, "book-service-photo-mobile-390.png");

        // "More" opens the sheet, with the picture larger above the text.
        await visitor.GetByTestId("service-about").TapAsync();
        await visitor.WaitForFunctionAsync("() => getComputedStyle(document.querySelector('[data-testid=service-sheet]')).opacity === '1'");
        await ExpectPictureAsync(visitor, "[data-testid=service-sheet-photo]");
        if (visitorStyled)
        {
            var large = (await visitor.GetByTestId("service-sheet-photo").BoundingBoxAsync()).ShouldNotBeNull();
            var text = (await visitor.GetByTestId("service-sheet-text").BoundingBoxAsync()).ShouldNotBeNull();
            large.Width.ShouldBeGreaterThanOrEqualTo(200);
            (large.Y + large.Height).ShouldBeLessThanOrEqualTo(text.Y, "above the text");
        }

        await CheckPageAsync(visitor, visitorStyled, null, "book-service-photo-sheet-mobile-390.png");
    }

    /// <summary>
    /// A small JPEG made here, by the browser itself: a square of <see cref="Side"/> pixels with a soft gradient and a
    /// round shape, drawn on a canvas and written out as JPEG. The test needs no file on disk.
    /// </summary>
    private static async Task<byte[]> PictureAsync(IPage page)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            side => {
                const canvas = document.createElement('canvas');
                canvas.width = side;
                canvas.height = side;
                const g = canvas.getContext('2d');
                const fill = g.createLinearGradient(0, 0, side, side);
                fill.addColorStop(0, '#fde68a');
                fill.addColorStop(1, '#f472b6');
                g.fillStyle = fill;
                g.fillRect(0, 0, side, side);
                g.fillStyle = '#6d28d9';
                g.beginPath();
                g.arc(side / 2, side / 2, side / 4, 0, Math.PI * 2);
                g.fill();
                return canvas.toDataURL('image/jpeg', 0.9);
            }
            """,
            Side);
        dataUrl.ShouldStartWith("data:image/jpeg;base64,");
        return Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
    }

    /// <summary>Waits until the picture has arrived and the browser has made an image of it, at the size it was drawn.</summary>
    private static async Task ExpectPictureAsync(IPage page, string selector)
        => await page.WaitForFunctionAsync(
            "([selector, side]) => { const picture = document.querySelector(selector); return !!picture && picture.complete && picture.naturalWidth === side; }",
            new object[] { selector, Side });

    /// <summary>Touch target (when styled), no sideways scroll, a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, bool styled, string? buttonTestId, string screenshot)
    {
        if (styled)
        {
            if (buttonTestId is not null)
            {
                (await page.GetByTestId(buttonTestId).BoundingBoxAsync()).ShouldNotBeNull().Height.ShouldBeGreaterThanOrEqualTo(44);
            }

            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(Width);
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