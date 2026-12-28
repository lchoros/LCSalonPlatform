using System.Globalization;
using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Identity;

/// <summary>
/// A salon owner starts their salon themselves, on a phone and at a desk: the email address and the link that proves it
/// (ADR 0169), the form behind the link and the done page (ADR 0075), signing in at the salon's own address with what
/// they just chose, and landing on getting started. Every page fits its width, is axe clean and is captured.
/// </summary>
public partial class SignUpE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    [Theory]
    [InlineData(390, 844, "mobile-390")]
    [InlineData(1280, 900, "desktop-1280")]
    public async Task A_new_owner_proves_their_email_starts_a_salon_signs_in_and_stands_before_the_getting_started_steps(int width, int height, string name)
    {
        // A slug no earlier run can have left behind: a slug is unique across the platform.
        var suffix = Random.Shared.Next(100_000, 999_999).ToString(CultureInfo.InvariantCulture);
        var slug = $"pilot-{suffix}";
        var email = $"owner@pilot-{suffix}.local";
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
            // Said again here: the browser's own switch did not stop the fade between two pages from being photographed.
            ReducedMotion = ReducedMotion.Reduce,
        });
        var page = await context.NewPageAsync();

        // 1. The platform's home page offers the door; behind it is one question.
        (await page.GotoAsync($"{app.BaseUrl}/")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await page.GetByTestId("start-signup").ClickAsync();
        await page.ReachAsync("**/signup");
        await CheckAsync("signup-email");
        await page.GetByLabel("Your email").FillAsync("not an email");
        await page.GetByRole(AriaRole.Button, new() { Name = "Send the link" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Enter an email such as name@example.com.")).ToBeVisibleAsync();
        await page.GetByLabel("Your email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("signup-link-sent")).ToBeVisibleAsync();
        await CheckAsync("signup-link-sent");

        // 2. A link cut short in the email says so and leads back; the whole one, opened on this test host's port, works.
        var message = app.Emails.Messages.Last(m => m.To == email);
        var link = app.BaseUrl + new Uri(LinkPattern().Match(message.TextBody ?? string.Empty).Value).PathAndQuery;
        await page.GotoAsync(link[..^20]);
        await Assertions.Expect(page.GetByTestId("signup-link-dead")).ToBeVisibleAsync();
        await CheckAsync("signup-link-dead");
        await Assertions.Expect(page.GetByTestId("signup-ask-again")).ToHaveAttributeAsync("href", "/signup");
        await page.GotoAsync(link);
        await Assertions.Expect(page.GetByLabel("Your email")).ToHaveValueAsync(email);
        await Assertions.Expect(page.GetByLabel("Your email")).Not.ToBeEditableAsync();

        // 3. One form: the salon, its address, where it is, and the owner's own login.
        await page.GetByLabel("Salon name").FillAsync($"Pilot {suffix}");
        await page.GetByLabel("Your web address").FillAsync(slug);
        await page.GetByLabel("England").CheckAsync();
        await page.GetByLabel("Your name").FillAsync("Pat Owner");
        await page.GetByLabel("Choose a password").FillAsync("Correct-horse-9");
        await CheckAsync("signup-form");
        await page.GetByTestId("signup-submit").ClickAsync();
        await page.ReachAsync("**/signup/done*");
        (await page.GetByTestId("signup-done").TextContentAsync()).ShouldBe($"Pilot {suffix} is ready");
        await CheckAsync("signup-done");

        // 4. The sign-in link names the salon's own address (the E2E host has no fixed public port, so the test
        // walks there itself); the owner signs in with what they just chose.
        (await page.GetByTestId("signup-sign-in").GetAttributeAsync("href")).ShouldNotBeNull().ShouldContain($"//{slug}.localhost");
        await page.GotoAsync($"{app.TenantUrl(slug)}/admin/settings/getting-started");
        await page.ReachAsync("**/account/login*");
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync("Correct-horse-9");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in" }).ClickAsync();

        // 5. Straight onto the steps: a new salon has reminders on and everything else ahead of it.
        await page.ReachAsync("**/admin/settings/getting-started");
        (await page.GetByTestId("setup-progress").TextContentAsync()).ShouldNotBeNull().Trim().ShouldBe("1 of 8 steps done.");

        async Task CheckAsync(string screenshot)
        {
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"{screenshot}-{name}.png"), FullPage = true });
            var axe = await page.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        }
    }

    [GeneratedRegex(@"https?://\S+/signup/salon\?token=\S+")]
    private static partial Regex LinkPattern();
}