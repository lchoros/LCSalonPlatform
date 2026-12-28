using System.Globalization;
using System.Text;
using Deque.AxeCore.Playwright;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Data;
using Salon.Services.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Identity;

/// <summary>
/// The rest of the back office in the dark (ADR 0128, the sweep): every page the first pass did not look at (reports,
/// services, products, staff, the checkout, the imports, the guide, the waitlist, the visit card, the consultation form,
/// getting started, team logins, every settings tab, My day, the payment pages), and on some a second state (a
/// confirmation opened, the errors of an empty form, a logo in its preview, a payment recorded), passes axe in the dark
/// on a phone and at a desk, shows no light patch (a surface the dark layer does not reach), and is captured for the
/// owner as own-look-&lt;page&gt;-dark-….png.
/// </summary>
public class DarkSweepE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string OwnerEmail = "dusk-owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    /// <summary>The page behind everything in the dark (stone-50 in the dark layer, #18131d).</summary>
    private const string DarkPage = "rgb(24, 19, 29)";

    /// <summary>
    /// Every visible box larger than a dot whose own background is light (relative luminance above 0.3), and the file
    /// pickers' buttons, which are a pseudo-element. Colours are read through a canvas so any colour syntax counts. Left
    /// out, as meant to stay light: the pictures of each look on the "Light or dark" page, the guide's pictures of the
    /// light pages, and the salon's logo shown on the white clients see it on.
    /// </summary>
    private const string LightPatches = """
        () => {
          const canvas = document.createElement('canvas');
          canvas.width = canvas.height = 1;
          const context = canvas.getContext('2d', { willReadFrequently: true });
          const rgba = colour => {
            context.clearRect(0, 0, 1, 1);
            context.fillStyle = '#000';
            context.fillStyle = colour;
            context.fillRect(0, 0, 1, 1);
            return context.getImageData(0, 0, 1, 1).data;
          };
          const channel = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
          const luminance = c => 0.2126 * channel(c[0]) + 0.7152 * channel(c[1]) + 0.0722 * channel(c[2]);
          const name = el => el.tagName.toLowerCase() + (el.dataset.testid ? `[${el.dataset.testid}]` : '') + '.' + String(el.className?.baseVal ?? el.className ?? '').trim().split(/\s+/).slice(0, 6).join('.');
          const found = [];
          const light = (el, colour, what) => {
            const c = rgba(colour);
            if (c[3] >= 128 && luminance(c) > 0.3) { found.push(`${what} ${name(el)} ${colour}`); }
          };
          for (const el of document.querySelectorAll('body *')) {
            // Light on purpose: the colour swatches, the guide's pictures of light pages, and the salon's logo, which sits on white
            // in the preview and on a light plate in the menu (ADR 0132), so a dark logo stays visible.
            if (el.closest('.look-swatch, .guide-shot, .salon-logo-plate, :has(> [data-testid=salon-logo-current])')) { continue; }
            const box = el.getBoundingClientRect();
            const style = getComputedStyle(el);
            if (style.display === 'none' || style.visibility === 'hidden' || box.width * box.height < 400) { continue; }
            light(el, style.backgroundColor, 'background');
            if (el.matches('input[type=file]')) { light(el, getComputedStyle(el, '::file-selector-button').backgroundColor, 'file button'); }
            if (el.matches('meter') && style.appearance !== 'none') { found.push(`the browser's own light meter ${name(el)}`); }
          }
          return found;
        }
        """;

    public static TheoryData<int, int> Sizes() => new() { { 390, 844 }, { 1280, 900 } };

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task Every_other_back_office_page_reads_well_in_the_dark(int width, int height)
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m), ("Colour", 90, 80m)]);
        await app.EnsureDemoStaffAsync(tenantId);
        await app.EnsureUserAsync(tenantId, OwnerEmail, "Dusk Owner", Role.Owner, Password);
        await app.UseDefaultSettingsAsync(tenantId);
        var lastName = "Gloam" + Random.Shared.Next(1000, 9999).ToString(CultureInfo.InvariantCulture);
        var (arrived, _, _, _) = await app.AddVisitDueNowAsync(tenantId, "Iris", lastName);
        await app.SetVisitStatusAsync(tenantId, arrived, AppointmentStatus.Arrived);
        var (withDeposit, _, _) = await app.AddVisitAsync(tenantId, "Dora", lastName, Duration.FromDays(3), deposit: 15m);
        var (noShow, clientId, _) = await app.AddVisitAsync(tenantId, "Nell", lastName, -Duration.FromDays(2), deposit: 0m, email: "nell@example.com", phoneE164: "+447700900457");
        await app.SetVisitStatusAsync(tenantId, noShow, AppointmentStatus.NoShow);
        var productId = await app.AddProductAsync(tenantId, "Dusk serum " + lastName, 18m, 4, 7m);
        await app.KeepFreedTimeAsync(tenantId, "Wren", lastName, "+447700900458");
        Guid serviceId = default, staffId = default;
        await app.InTenantAsync(tenantId, async services =>
        {
            var db = services.GetRequiredService<SalonDbContext>();
            await db.SalonLogos.ExecuteDeleteAsync();
            serviceId = await db.Services.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
            staffId = await db.StaffMembers.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
            var owner = (await services.GetRequiredService<IUserService>().FindByEmailAsync(OwnerEmail)).ShouldNotBeNull();
            (await services.GetRequiredService<IOwnLookService>().SetAsync(owner.Id, Look.Dark)).ShouldBeTrue();
        });

        try
        {
            await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            var root = app.TenantUrl(Slug);
            (await page.GotoAsync(root + "/account/login")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await page.GetByLabel("Email").FillAsync(OwnerEmail);
            await page.GetByLabel("Password").FillAsync(Password);
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await page.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");
            var styled = await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)");

            // Each page, and where it matters a second state of it ("-then"): a payment recorded (so the reports that
            // follow draw their chart and bars), a confirmation opened, the errors of an empty form, a logo uploaded.
            var pages = new (string Path, string Name, Func<IPage, Task>? Then)[]
            {
                ($"/admin/payments/checkout/{arrived}", "checkout", PayAsync),
                ("/admin/reports", "reports", null),
                ("/admin/services", "services", null),
                ($"/admin/services/{serviceId}", "service-edit", null),
                ($"/admin/services/{serviceId}/staff", "service-staff", null),
                ("/admin/services/categories", "categories", null),
                ("/admin/products", "products", null),
                ($"/admin/products/{productId}", "product-card", null),
                ($"/admin/products/{productId}/edit", "product-edit", null),
                ("/admin/staff", "staff", null),
                ($"/admin/staff/{staffId}/edit", "staff-edit", null),
                ($"/admin/staff/{staffId}/leaving", "staff-leaving", null),
                ($"/admin/staff/{staffId}/hours", "working-hours", null),
                ($"/admin/staff/{staffId}/time-off", "time-off", null),
                ("/admin/staff/commission", "commission", null),
                ($"/admin/payments/deposits/{withDeposit}", "deposit", null),
                ($"/admin/payments/fees/{noShow}", "fee", null),
                ("/admin/payments/sales", "sales", null),
                ("/admin/payments/sale", "counter-sale", null),
                ("/admin/payments/vouchers", "vouchers", null),
                ("/admin/payments/vouchers/new", "voucher-new", null),
                ("/admin/clients/import", "import-clients", null),
                ("/admin/appointments/import", "import-diary", null),
                ("/admin/services/import", "import-price-list", null),
                ("/admin/products/import", "import-products", null),
                ("/admin/guide", "guide", null),
                ("/admin/appointments/waitlist", "waitlist", OpenConfirmAsync),
                ("/admin/appointments/without-outcome", "without-outcome", null),
                ("/admin/appointments/new", "book-for-client", null),
                ($"/admin/appointments/calendar/{arrived}", "visit-card", null),
                ("/admin/clients", "clients", null),
                ("/admin/clients/new", "client-new", SubmitEmptyAsync),
                ($"/admin/clients/{clientId}/consultations/new", "consultation", null),
                ("/admin/my-day", "my-day", null),
                ("/admin/settings/getting-started", "getting-started", null),
                ("/admin/settings/team", "team-logins", null),
                ("/admin/settings/team/new", "team-login-new", null),
                ("/admin/settings/salon-details", "salon-details", null),
                ("/admin/settings/about-us", "about-us", null),
                ("/admin/settings/look", "logo-and-colour", UploadLogoAsync),
                ("/admin/settings/start-times", "start-times", null),
                ("/admin/settings/booking-gaps", "booking-gaps", null),
                ("/admin/settings/cancellation-policy", "cancellation-policy", null),
                ("/admin/settings/payment-methods", "payment-methods", null),
                ("/admin/settings/next-visit", "next-visit", null),
                ("/admin/settings/daily-summary", "daily-summary", null),
                ("/admin/settings/messages", "messages", null),
                ("/admin/settings/waitlist", "waitlist-settings", null),
                ("/admin/settings/privacy", "privacy", null),
                ("/admin/settings/your-data", "your-data", null),
            };
            var label = width < 640 ? "mobile" : "desk";
            var problems = new List<string>();
            async Task CheckAsync(string name)
            {
                (await page.Locator("html").GetAttributeAsync("data-theme")).ShouldBe("dark", name);
                problems.AddRange((await CheckPageAsync(page, styled, width, $"own-look-{name}-dark-{label}-{width}.png")).Select(p => $"{name}: {p}"));
            }

            foreach (var (path, name, then) in pages)
            {
                (await page.GotoAsync(root + path)).ShouldNotBeNull().Ok.ShouldBeTrue(path);
                await CheckAsync(name);
                if (then is not null)
                {
                    await then(page);
                    await CheckAsync(name + "-then");
                }
            }

            // The calendar (the unfinished items of the first pass): hours outside work a clear step darker than the
            // working card, the chosen Day or Week lighter than its track; and the menu's icons grey at rest.
            (await page.GotoAsync(root + "/admin/appointments/calendar")).ShouldNotBeNull().Ok.ShouldBeTrue();
            if (styled)
            {
                var looks = await page.EvaluateAsync<double[]>(
                    """
                    () => {
                      const canvas = document.createElement('canvas');
                      canvas.width = canvas.height = 1;
                      const g = canvas.getContext('2d', { willReadFrequently: true });
                      const channel = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
                      const luminance = colour => {
                        g.clearRect(0, 0, 1, 1);
                        g.fillStyle = colour;
                        g.fillRect(0, 0, 1, 1);
                        const c = g.getImageData(0, 0, 1, 1).data;
                        return 0.2126 * channel(c[0]) + 0.7152 * channel(c[1]) + 0.0722 * channel(c[2]);
                      };
                      const background = selector => luminance(getComputedStyle(document.querySelector(selector)).backgroundColor);
                      return [background('.cal'), background('.cal-cell.is-off'), background('.cal-switch'), background('.cal-switch a[aria-current=page]')];
                    }
                    """);
                var (card, closed, track, chosen) = (looks[0], looks[1], looks[2], looks[3]);
                ((card + 0.05) / (closed + 0.05)).ShouldBeGreaterThanOrEqualTo(1.1, "closed hours read apart from working hours");
                chosen.ShouldBeGreaterThan(track, "the chosen view is lifted out of its track, lighter");
                (await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('.nav-link:not([aria-current=true])'), '::before').backgroundColor"))
                    .ShouldBe("rgb(170, 162, 180)", "the menu's icons at rest are the secondary grey (#aaa2b4), not the accent");
            }

            // Set DARK_SWEEP_REPORT to a path prefix to keep the whole list while tuning the dark layer.
            var dump = Environment.GetEnvironmentVariable("DARK_SWEEP_REPORT");
            if (!string.IsNullOrEmpty(dump))
            {
                await File.WriteAllTextAsync($"{dump}-{width}.txt", string.Join(Environment.NewLine, problems), Encoding.UTF8);
            }

            problems.ShouldBeEmpty();
        }
        finally
        {
            // The other browser tests share this salon: no logo, the default settings.
            await app.InTenantAsync(tenantId, services => services.GetRequiredService<SalonDbContext>().SalonLogos.ExecuteDeleteAsync());
            await app.UseDefaultSettingsAsync(tenantId);
        }
    }

    /// <summary>Records the payment of the arrived visit at the till, by cash.</summary>
    private static async Task PayAsync(IPage page)
    {
        var checkout = new Uri(page.Url).AbsolutePath;
        await page.GetByTestId("pay-bill").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync("The payment has been recorded.");
        await page.ReachAsync(url => new Uri(url).AbsolutePath == checkout);
    }

    /// <summary>Opens "Take off the list" on the first waiting client: the question and its red button.</summary>
    private static async Task OpenConfirmAsync(IPage page)
    {
        var confirm = page.GetByTestId("confirm-waiting-remove").First;
        await confirm.Locator("summary").ClickAsync();
        await Assertions.Expect(confirm.GetByTestId("waiting-remove-form")).ToBeVisibleAsync();
    }

    /// <summary>Sends the new-client form empty, so it comes back with its messages.</summary>
    private static async Task SubmitEmptyAsync(IPage page)
    {
        await page.GetByTestId("create-client-form").Locator("button[type=submit]").ClickAsync();
        await Assertions.Expect(page.Locator(".field-error:not(:empty), .notice-error").First).ToBeVisibleAsync();
    }

    /// <summary>Uploads a logo of dark words on a clear background, the kind that vanishes on a dark box.</summary>
    private static async Task UploadLogoAsync(IPage page)
    {
        var dataUrl = await page.EvaluateAsync<string>(
            """
            () => {
              const canvas = document.createElement('canvas');
              canvas.width = 480;
              canvas.height = 120;
              const g = canvas.getContext('2d');
              g.fillStyle = '#1c1917';
              g.font = 'bold 64px serif';
              g.textBaseline = 'middle';
              g.fillText('Studio 20', 12, 60);
              return canvas.toDataURL('image/png');
            }
            """);
        // The picker makes a large picture smaller as it is chosen (ADR 0121): the page's script must be there first.
        await page.WaitForFunctionAsync("() => document.readyState === 'complete'");
        await page.GetByLabel("Choose a logo").SetInputFilesAsync(new FilePayload { Name = "logo.png", MimeType = "image/png", Buffer = Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]) });
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload logo" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Logo saved." })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("salon-logo-current")).ToBeVisibleAsync();
        if (await page.EvaluateAsync<bool>("() => Array.from(document.styleSheets).some(s => s.href && s.cssRules.length > 0)"))
        {
            (await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('[data-testid=salon-logo-current]').parentElement).backgroundColor"))
                .ShouldBe("rgb(255, 255, 255)", "the logo is previewed on the white clients see it on");
        }
    }

    /// <summary>The page's own colour and no sideways scroll (when styled), a screenshot, then any light patch and axe's findings.</summary>
    private static async Task<string[]> CheckPageAsync(IPage page, bool styled, int width, string screenshot)
    {
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.getAnimations().some(a => a.playState === 'running')");
        string[] patches = [];
        if (styled)
        {
            (await page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).backgroundColor")).ShouldBe(DarkPage, screenshot);
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width, screenshot);
            patches = await page.EvaluateAsync<string[]>(LightPatches);
        }

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, screenshot),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        return [.. patches.Select(p => "light patch: " + p), .. axe.Violations.Select(v => $"axe {v.Id}: {v.Help} ({string.Join(", ", v.Nodes.Take(3).Select(n => n.Html))})")];
    }
}