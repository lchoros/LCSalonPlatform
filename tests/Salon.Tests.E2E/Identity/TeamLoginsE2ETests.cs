using System.Globalization;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Core.Identity;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Identity;

/// <summary>
/// The owner on a phone gives their receptionist a login (ADR 0076): Settings → Team logins, one form, a starting
/// password handed over in person — and the receptionist signs in and stands in front of the diary. The pages fit
/// 390 px and are axe clean. Or the owner leaves the password empty and the person chooses their own by email (ADR 0148).
/// </summary>
public class TeamLoginsE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Slug = "studio-20";
    private const string Email = "owner@studio-20.local";
    private const string Password = "Studio20!e2e";

    [Fact]
    public async Task The_owner_adds_a_receptionist_login_and_the_receptionist_lands_on_the_diary()
    {
        var tenantId = await app.EnsureTenantAsync(Slug, "Studio 20", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureUserAsync(tenantId, Email, "Studio 20 Owner", Role.Owner, Password);

        // A person no earlier run can have left behind: an email is unique per salon.
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var ritaEmail = $"rita-{suffix}@studio-20.local";
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        var page = await context.NewPageAsync();

        var response = await page.GotoAsync($"{app.TenantUrl(Slug)}/admin/settings/team");
        response.ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByLabel("Email").FillAsync(Email);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/settings/team");

        // 1. The list names the owner's own login; adding one is one form.
        await Assertions.Expect(page.GetByTestId("team-logins")).ToContainTextAsync("Studio 20 Owner");
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, "team-logins-mobile-390.png"),
            FullPage = true,
        });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));

        await page.GetByTestId("add-login").ClickAsync();
        await page.ReachAsync("**/admin/settings/team/new");
        await page.GetByLabel("Name", new PageGetByLabelOptions { Exact = true }).FillAsync($"Rita {suffix}");
        await page.GetByLabel("Email").FillAsync(ritaEmail);
        await page.GetByLabel("Receptionist").CheckAsync();
        await page.GetByLabel("Starting password").FillAsync("Front-desk-9");
        await page.GetByTestId("create-login-submit").ClickAsync();
        await page.ReachAsync("**/admin/settings/team");
        await Assertions.Expect(page.GetByTestId("flash")).ToHaveTextAsync($"Rita {suffix} can sign in now.");

        // 2. Rita signs in with what she was handed and stands in front of the diary; Settings holds no team tab for her.
        var rita = await context.Browser!.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        await using (rita)
        {
            var her = await rita.NewPageAsync();
            (await her.GotoAsync($"{app.TenantUrl(Slug)}/admin/appointments")).ShouldNotBeNull().Ok.ShouldBeTrue();
            await her.GetByLabel("Email").FillAsync(ritaEmail);
            await her.GetByLabel("Password").FillAsync("Front-desk-9");
            await her.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
            await her.ReachAsync("**/admin/appointments*");
            await Assertions.Expect(her.GetByTestId("day")).ToBeVisibleAsync();
        }
    }

    [Fact]
    public async Task A_login_without_a_password_is_invited_by_email_and_the_person_chooses_their_own()
    {
        const string slug = "studio-invite";
        const string ownerEmail = "owner@studio-invite.local";
        var tenantId = await app.EnsureTenantAsync(slug, "Studio Invite", [("Cut & blow-dry", 45, 45m)]);
        await app.EnsureUserAsync(tenantId, ownerEmail, "Olivia Owner", Role.Owner, Password);
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var ritaEmail = $"rita-{suffix}@studio-invite.local";
        var phone = new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 390, Height = 844 } };
        await using var context = await app.Browser.NewContextAsync(phone);
        var page = await context.NewPageAsync();

        (await page.GotoAsync($"{app.TenantUrl(slug)}/admin/settings/team/new")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByLabel("Email").FillAsync(ownerEmail);
        await page.GetByLabel("Password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await page.ReachAsync("**/admin/settings/team/new");

        // 1. No starting password: Rita is emailed a link, and the list says she has not come in yet.
        await page.GetByLabel("Name", new PageGetByLabelOptions { Exact = true }).FillAsync($"Rita {suffix}");
        await page.GetByLabel("Email").FillAsync(ritaEmail);
        await page.GetByLabel("Receptionist").CheckAsync();
        await ShootAsync(page, "team-login-new-mobile-390.png");
        await page.GetByTestId("create-login-submit").ClickAsync();
        await page.ReachAsync("**/admin/settings/team");
        var row = page.GetByTestId("team-login").Filter(new LocatorFilterOptions { HasText = ritaEmail });
        await Assertions.Expect(row.GetByTestId("team-login-invited")).ToBeVisibleAsync();
        await ShootAsync(page, "team-logins-invited-mobile-390.png");

        // 2. The owner sends it again; the newest email holds the link that works.
        await row.GetByTestId("invite-login").ClickAsync();
        await Assertions.Expect(page.GetByTestId("flash")).ToContainTextAsync($"We’ve emailed Rita {suffix} a link");
        app.Emails.Messages.Count(m => m.To == ritaEmail).ShouldBe(2);
        var text = app.Emails.Messages.Last(m => m.To == ritaEmail).TextBody.ShouldNotBeNull();
        var link = new Uri(text.Split('\n').Single(line => line.StartsWith("https://", StringComparison.Ordinal)));

        // 3. Rita chooses her password on her own phone and stands in front of the diary.
        await using var hers = await app.Browser.NewContextAsync(phone);
        var her = await hers.NewPageAsync();
        (await her.GotoAsync($"{app.TenantUrl(slug)}{link.PathAndQuery}")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await Assertions.Expect(her.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Choose your password" })).ToBeVisibleAsync();
        await ShootAsync(her, "invitation-choose-password-mobile-390.png");
        await her.Locator("#Password").FillAsync("My-own-choice-9");
        await her.Locator("#ConfirmPassword").FillAsync("My-own-choice-9");
        await her.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save the password" }).ClickAsync();
        await her.ReachAsync("**/account/login*");
        await her.GetByLabel("Email").FillAsync(ritaEmail);
        await her.GetByLabel("Password").FillAsync("My-own-choice-9");
        await her.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();
        await her.ReachAsync(url => new Uri(url).AbsolutePath == "/admin");

        await page.ReloadAsync();
        await Assertions.Expect(row.GetByTestId("team-login-invited")).ToHaveCountAsync(0);
        await Assertions.Expect(row.GetByTestId("invite-login")).ToHaveCountAsync(0);
    }

    /// <summary>The page fits 390 px and is axe clean, kept as a picture.</summary>
    private static async Task ShootAsync(IPage page, string file)
    {
        // The page still fades in after a click: the picture and axe must see the finished one.
        await page.WaitForFunctionAsync("() => !document.getAnimations().some(a => a.playState === 'running')");
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(390);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, file), FullPage = true });
        var axe = await page.RunAxe();
        axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
    }
}