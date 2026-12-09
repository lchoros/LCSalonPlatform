using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Core.Staff;
using Salon.Data;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Pictures;

/// <summary>
/// A photo straight from a phone camera is made smaller in the browser before it is sent (ADR 0121), on each of the
/// three picture forms: a staff member's face, a service's picture and the salon's photos on "About us". A picture over
/// 512 KB is accepted and shown; one already under the cap reaches the server byte for byte as chosen; a file the
/// browser cannot read stays in the input as chosen and gets the server's existing refusal. The test pictures are made
/// by the browser itself (a gradient, shapes and a little seeded noise, so they compress like a photo), so the walk
/// needs no file on disk and no package.
/// </summary>
public partial class ShrinkPictureE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "shrink-studio";
    private const string Email = "owner@shrink-studio.example";
    private const string Password = "Shrink-photos-2026!";
    private const string Person = "Mia Moss";
    private const string Service = "Cut & blow-dry";
    private const int Width = 390;

    [Fact]
    public async Task On_a_phone_the_owner_adds_a_large_photo_of_the_salon_a_turned_one_a_small_one_and_a_broken_one()
    {
        var tenantId = await PrepareAsync();
        var page = await SignInAsync("/admin/settings/about-us");
        var photos = page.GetByRole(AriaRole.Region, new PageGetByRoleOptions { Name = "Photos of the salon" });
        var input = page.GetByLabel("Choose a photo");
        var status = photos.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Photo made smaller" });
        var add = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add photo" });

        // A large photo: made smaller to a JPEG under the cap, the line under the input says by how much.
        var large = await PictureAsync(page, 3000, 2250, "image/jpeg");
        large.Length.ShouldBeGreaterThan(PictureRules.MaxBytes, "the test photo must be over the cap to prove anything");
        await ChooseAsync(input, "IMG_2041.jpg", "image/jpeg", large);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "shrunk");
        await Assertions.Expect(status).ToHaveTextAsync(ShrunkLine());
        var chosen = await ChosenAsync(input);
        chosen.Size.ShouldBeLessThanOrEqualTo(PictureRules.MaxBytes);
        chosen.Type.ShouldBe("image/jpeg");
        chosen.Name.ShouldBe("IMG_2041.jpg");
        await page.GetByLabel("What the photo shows").FillAsync("The reception desk with flowers");
        await CheckPageAsync(page, "settings-about-us-photo-shrunk-mobile-390.png");
        await add.ClickAsync();
        await ExpectAnswerAsync(page, "Photo added.");
        var stored = await SalonPhotosAsync(tenantId);
        stored.Count.ShouldBe(1);
        stored[0].ContentType.ShouldBe(PictureRules.Jpeg);
        stored[0].Bytes.Length.ShouldBeLessThanOrEqualTo(PictureRules.MaxBytes);
        var (width, height) = JpegSize(stored[0].Bytes);
        Math.Max(width, height).ShouldBeLessThanOrEqualTo(PictureRules.GalleryLongestSide);
        width.ShouldBeGreaterThan(height, "a landscape photo stays landscape");
        await WaitForPicturesAsync(page, "[data-testid=salon-photo-thumb]");

        // A photo the camera stored on its side with an EXIF note to turn it: made smaller the way it is meant to stand.
        var turned = WithOrientation(await PictureAsync(page, 2400, 1600, "image/jpeg"), 6);
        turned.Length.ShouldBeGreaterThan(PictureRules.MaxBytes);
        await ChooseAsync(input, "IMG_2042.jpg", "image/jpeg", turned);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "shrunk");
        await page.GetByLabel("What the photo shows").FillAsync("The way in, seen from the street");
        await add.ClickAsync();
        await ExpectAnswerAsync(page, "Photo added.");
        (width, height) = JpegSize((await SalonPhotosAsync(tenantId))[1].Bytes);
        height.ShouldBeGreaterThan(width, "turned upright, as the camera noted");
        height.ShouldBeLessThanOrEqualTo(PictureRules.GalleryLongestSide);

        // A small picture is sent as chosen, byte for byte, and nothing is said under the input.
        var small = await PictureAsync(page, 400, 300, "image/jpeg");
        small.Length.ShouldBeLessThan(PictureRules.MaxBytes);
        await ChooseAsync(input, "small.jpg", "image/jpeg", small);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "kept");
        (await StatusLineAsync(page, "salon-photo-shrunk")).ShouldBeEmpty();
        await page.GetByLabel("What the photo shows").FillAsync("Two styling chairs by the window");
        await add.ClickAsync();
        await ExpectAnswerAsync(page, "Photo added.");
        (await SalonPhotosAsync(tenantId))[2].Bytes.ShouldBe(small);

        // A file the browser cannot read: left in the input as chosen, and the server refuses it as before.
        var broken = Noise(PictureRules.MaxBytes + 90_000);
        await ChooseAsync(input, "broken.jpg", "image/jpeg", broken);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "kept");
        chosen = await ChosenAsync(input);
        (chosen.Name, chosen.Size).ShouldBe(("broken.jpg", broken.Length), "the owner's own choice stays in the input");
        (await StatusLineAsync(page, "salon-photo-shrunk")).ShouldBeEmpty();
        await page.GetByLabel("What the photo shows").FillAsync("Not a photo at all");
        await add.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("That photo is larger than 512 KB.");
        (await SalonPhotosAsync(tenantId)).Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_owner_sends_a_large_face_at_once_and_it_waits_until_it_is_smaller()
    {
        var tenantId = await PrepareAsync();
        var staffId = await PersonAsync(tenantId);
        var page = await SignInAsync($"/admin/staff/{staffId}/edit");
        var input = page.GetByLabel("Choose a picture");
        var upload = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload photo" });

        // Upload is pressed in the same moment the photo is chosen, so it is certainly still being made smaller: the
        // button says it is busy, the line under the input says why, and the press waits for the smaller copy.
        var large = await PictureAsync(page, 3000, 3000, "image/jpeg");
        large.Length.ShouldBeGreaterThan(PictureRules.MaxBytes);
        await page.WaitForFunctionAsync("() => document.readyState === 'complete'");
        var atThePress = await input.EvaluateAsync<string[]>(
            """
            (input, base64) => {
                const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
                const transfer = new DataTransfer();
                transfer.items.add(new File([bytes], 'selfie.jpg', { type: 'image/jpeg' }));
                input.files = transfer.files;
                input.dispatchEvent(new Event('change', { bubbles: true }));
                const button = input.form.querySelector('[data-testid=staff-photo-upload]');
                const seen = [input.dataset.shrinkState, button.getAttribute('aria-busy'), button.getAttribute('aria-disabled'), document.getElementById('staff-photo-shrunk').textContent, String(input.files[0].size)];
                input.form.requestSubmit(button);
                return seen;
            }
            """,
            Convert.ToBase64String(large));
        atThePress.ShouldBe(["working", "true", "true", "Making the photo smaller…", large.Length.ToString(CultureInfo.InvariantCulture)]);
        await ExpectAnswerAsync(page, "Photo saved.");
        var face = (await StaffPhotoAsync(tenantId, staffId)).ShouldNotBeNull();
        face.ContentType.ShouldBe(PictureRules.Jpeg);
        face.Bytes.Length.ShouldBeLessThanOrEqualTo(PictureRules.MaxBytes);
        JpegSize(face.Bytes).ShouldBe((PictureRules.FaceLongestSide, PictureRules.FaceLongestSide));
        await page.WaitForFunctionAsync("() => { const face = document.querySelector('[data-testid=staff-photo] img[data-avatar=photo]'); return !!face && face.complete && face.naturalWidth > 0; }");
        await CheckPageAsync(page, "staff-photo-shrunk-mobile-390.png");

        // A small PNG is sent as chosen.
        var small = await PictureAsync(page, 96, 96, "image/png");
        await ChooseAsync(input, "face.png", "image/png", small);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "kept");
        await upload.ClickAsync();
        await ExpectAnswerAsync(page, "Photo saved.");
        (await StaffPhotoAsync(tenantId, staffId)).ShouldNotBeNull().Bytes.ShouldBe(small);

        // Bytes no browser can read keep their place and meet the server's refusal.
        var broken = Noise(PictureRules.MaxBytes + 1);
        await ChooseAsync(input, "broken.jpg", "image/jpeg", broken);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "kept");
        (await ChosenAsync(input)).Size.ShouldBe(broken.Length);
        await upload.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("That picture is larger than 512 KB.");
        (await StaffPhotoAsync(tenantId, staffId)).ShouldNotBeNull().Bytes.ShouldBe(small, "the refused file changed nothing");
    }

    [Fact]
    public async Task The_owner_gives_a_service_a_large_see_through_png_and_it_arrives_as_a_smaller_jpeg()
    {
        var tenantId = await PrepareAsync();
        var serviceId = await ServiceIdAsync(tenantId);
        var page = await SignInAsync($"/admin/services/{serviceId}");
        var input = page.GetByLabel("Choose a picture");
        var upload = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload picture" });

        // A large PNG with see-through parts: laid on white and made a JPEG under the cap.
        var large = await PictureAsync(page, 2200, 2200, "image/png", seeThrough: true);
        large.Length.ShouldBeGreaterThan(PictureRules.MaxBytes);
        await ChooseAsync(input, "logo.png", "image/png", large);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "shrunk");
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Photo made smaller" })).ToHaveTextAsync(ShrunkLine());
        (await ChosenAsync(input)).Name.ShouldBe("logo.jpg");
        await upload.ClickAsync();
        await ExpectAnswerAsync(page, "Picture saved.");
        var picture = (await ServicePhotoAsync(tenantId, serviceId)).ShouldNotBeNull();
        picture.ContentType.ShouldBe(PictureRules.Jpeg);
        picture.Bytes.Length.ShouldBeLessThanOrEqualTo(PictureRules.MaxBytes);
        JpegSize(picture.Bytes).ShouldBe((PictureRules.ServiceLongestSide, PictureRules.ServiceLongestSide));
        await CheckPageAsync(page, "service-photo-shrunk-mobile-390.png");

        // A small JPEG is sent as chosen.
        var small = await PictureAsync(page, 300, 300, "image/jpeg");
        await ChooseAsync(input, "cut.jpg", "image/jpeg", small);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "kept");
        await upload.ClickAsync();
        await ExpectAnswerAsync(page, "Picture saved.");
        (await ServicePhotoAsync(tenantId, serviceId)).ShouldNotBeNull().Bytes.ShouldBe(small);

        // Bytes no browser can read keep their place and meet the server's refusal.
        var broken = Noise(2 * PictureRules.MaxBytes);
        await ChooseAsync(input, "broken.jpg", "image/jpeg", broken);
        await Assertions.Expect(input).ToHaveAttributeAsync("data-shrink-state", "kept");
        (await ChosenAsync(input)).Size.ShouldBe(broken.Length);
        await upload.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("That picture is larger than 512 KB.");
    }

    /// <summary>The salon, its owner and a clean slate of pictures; the person and the service are found or made by the tests that need them.</summary>
    private async Task<Guid> PrepareAsync()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Shrink Studio", [(Service, 45, 45m)]);
        await app.UseDefaultSettingsAsync(tenantId);
        await app.EnsureUserAsync(tenantId, Email, "Shrink Owner", Role.Owner, Password);
        await app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            await db.SalonPhotos.ExecuteDeleteAsync();
            await db.StaffPhotos.ExecuteDeleteAsync();
            await db.ServicePhotos.ExecuteDeleteAsync();
        });
        return tenantId;
    }

    private async Task<Guid> PersonAsync(Guid tenantId)
    {
        var id = Guid.Empty;
        await app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            var person = await db.StaffMembers.FirstOrDefaultAsync(s => s.DisplayName == Person);
            if (person is null)
            {
                person = new StaffMember { DisplayName = Person, SortOrder = 1, CreatedAt = SystemClock.Instance.GetCurrentInstant() };
                db.StaffMembers.Add(person);
                await db.SaveChangesAsync();
            }

            id = person.Id;
        });
        return id;
    }

    private async Task<Guid> ServiceIdAsync(Guid tenantId)
    {
        var id = Guid.Empty;
        await app.InTenantAsync(tenantId, async services =>
            id = await services.GetRequiredService<SalonDbContext>().Services.Where(s => s.Name == Service).Select(s => s.Id).SingleAsync());
        return id;
    }

    private async Task<List<(string ContentType, byte[] Bytes)>> SalonPhotosAsync(Guid tenantId)
    {
        List<(string, byte[])> photos = [];
        await app.InTenantAsync(tenantId, async services =>
            photos = (await services.GetRequiredService<SalonDbContext>().SalonPhotos.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync())
                .Select(p => (p.ContentType, p.Bytes))
                .ToList());
        return photos;
    }

    private async Task<(string ContentType, byte[] Bytes)?> StaffPhotoAsync(Guid tenantId, Guid staffId)
    {
        (string, byte[])? photo = null;
        await app.InTenantAsync(tenantId, async services =>
        {
            var found = await services.GetRequiredService<SalonDbContext>().StaffPhotos.AsNoTracking().SingleOrDefaultAsync(p => p.StaffMemberId == staffId);
            photo = found is null ? null : (found.ContentType, found.Bytes);
        });
        return photo;
    }

    private async Task<(string ContentType, byte[] Bytes)?> ServicePhotoAsync(Guid tenantId, Guid serviceId)
    {
        (string, byte[])? photo = null;
        await app.InTenantAsync(tenantId, async services =>
        {
            var found = await services.GetRequiredService<SalonDbContext>().ServicePhotos.AsNoTracking().SingleOrDefaultAsync(p => p.ServiceId == serviceId);
            photo = found is null ? null : (found.ContentType, found.Bytes);
        });
        return photo;
    }

    /// <summary>A phone-sized page with the owner signed in at <paramref name="path"/>.</summary>
    private async Task<IPage> SignInAsync(string path)
    {
        var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = Width, Height = 844 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.TenantUrl(Slug) + path);
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**" + path);
        return page;
    }

    /// <summary>Picks a file as the owner would, once the page and its scripts have finished loading.</summary>
    private static async Task ChooseAsync(ILocator input, string name, string type, byte[] bytes)
    {
        await input.Page.WaitForFunctionAsync("() => document.readyState === 'complete'");
        await input.SetInputFilesAsync(new FilePayload { Name = name, MimeType = type, Buffer = bytes });
    }

    /// <summary>What the input holds now: the file the form would send.</summary>
    private static async Task<(string Name, string Type, int Size)> ChosenAsync(ILocator input)
    {
        var file = await input.EvaluateAsync<string[]>("e => [e.files[0].name, e.files[0].type, String(e.files[0].size)]");
        return (file[0], file[1], int.Parse(file[2], CultureInfo.InvariantCulture));
    }

    private static async Task<string> StatusLineAsync(IPage page, string id)
        => (await page.Locator("#" + id).TextContentAsync() ?? string.Empty).Trim();

    /// <summary>The post comes back to the same page, so wait for what it left there rather than for the address.</summary>
    private static async Task ExpectAnswerAsync(IPage page, string answer)
    {
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = answer })).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("() => document.readyState === 'complete'");
    }

    /// <summary>
    /// A picture made by the browser: a gradient (or nothing, for <paramref name="seeThrough"/>), overlapping coloured
    /// circles and seeded noise of a few levels, the way a camera's sensor leaves it, encoded at high quality.
    /// </summary>
    private static async Task<byte[]> PictureAsync(IPage page, int width, int height, string type, bool seeThrough = false)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            ([width, height, type, seeThrough]) => {
                const canvas = document.createElement('canvas');
                canvas.width = width;
                canvas.height = height;
                const g = canvas.getContext('2d');
                if (!seeThrough) {
                    const fill = g.createLinearGradient(0, 0, width, height);
                    fill.addColorStop(0, '#fde68a');
                    fill.addColorStop(1, '#6d28d9');
                    g.fillStyle = fill;
                    g.fillRect(0, 0, width, height);
                }
                for (let i = 0; i < 40; i++) {
                    g.fillStyle = `hsla(${(i * 37) % 360}, 70%, 60%, 0.8)`;
                    g.beginPath();
                    g.arc((i * 997) % width, (i * 571) % height, Math.max(8, Math.min(width, height) / 12 + (i * 13) % 90), 0, 2 * Math.PI);
                    g.fill();
                }
                const image = g.getImageData(0, 0, width, height);
                const d = image.data;
                let seed = 7;
                for (let i = 0; i < d.length; i += 4) {
                    seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                    const n = ((seed >> 16) % 13) - 6;
                    d[i] += n; d[i + 1] += n; d[i + 2] += n;
                }
                g.putImageData(image, 0, 0);
                return canvas.toDataURL(type, 0.95);
            }
            """,
            new object[] { width, height, type, seeThrough });
        dataUrl.ShouldStartWith($"data:{type};base64,");
        return Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
    }

    /// <summary>Bytes no browser reads as a picture: seeded noise, so no signature of any kind of image.</summary>
    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        new Random(121).NextBytes(bytes);
        bytes[0] = 0x00;
        return bytes;
    }

    /// <summary>
    /// The JPEG with an EXIF segment saying how to turn it (<paramref name="orientation"/> 6: a quarter turn clockwise),
    /// put after the JFIF segment the browser wrote: what a phone writes when it is held upright.
    /// </summary>
    private static byte[] WithOrientation(byte[] jpeg, ushort orientation)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, // APP1, length 34
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
            (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, // big-endian TIFF, first directory at 8
            0x00, 0x01, // one entry
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, (byte)(orientation >> 8), (byte)orientation, 0x00, 0x00, // Orientation, SHORT, 1
            0x00, 0x00, 0x00, 0x00, // no next directory
        ];
        var at = 2;
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0)
        {
            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4));
        }

        return [.. jpeg.AsSpan(0, at), .. exif, .. jpeg.AsSpan(at)];
    }

    /// <summary>The width and height a JPEG says it has, read from its frame header.</summary>
    private static (int Width, int Height) JpegSize(byte[] jpeg)
    {
        var at = 2;
        while (at + 9 < jpeg.Length)
        {
            if (jpeg[at] != 0xFF)
            {
                at++;
                continue;
            }

            var marker = jpeg[at + 1];
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                return (BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 7)), BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 5)));
            }

            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
        }

        throw new InvalidOperationException("no frame header in the JPEG");
    }

    /// <summary>Waits until every picture matching <paramref name="selector"/> has arrived and been made into an image.</summary>
    private static async Task WaitForPicturesAsync(IPage page, string selector)
        => await page.WaitForFunctionAsync(
            "selector => { const all = [...document.querySelectorAll(selector)]; return all.length > 0 && all.every(p => p.complete && p.naturalWidth > 0); }",
            selector);

    /// <summary>Nothing fading (ADR 0092), no sideways scroll (when styled), a screenshot for the PR and an axe pass.</summary>
    private static async Task CheckPageAsync(IPage page, string screenshot)
    {
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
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

    /// <summary>"Photo made smaller: 4.1 MB → 380 KB." and the like.</summary>
    [GeneratedRegex(@"^Photo made smaller: \d+(\.\d)? MB → \d+ KB\.$")]
    private static partial Regex ShrunkLine();
}