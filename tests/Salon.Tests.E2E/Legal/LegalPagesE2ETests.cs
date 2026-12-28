using System.Text.RegularExpressions;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Legal;

/// <summary>
/// The platform's privacy notice, terms and data processing terms (ADR 0174), on a phone and at a desk: reached from
/// the footer without signing in, and named at both steps of opening a salon. Every page fits its width, is axe clean
/// and is captured.
/// </summary>
public partial class LegalPagesE2ETests(OperatorAppFixture app) : IClassFixture<OperatorAppFixture>
{
    [Theory]
    [InlineData(390, 844, "mobile-390")]
    [InlineData(1280, 900, "desktop-1280")]
    public async Task A_visitor_reads_the_three_pages_and_meets_the_terms_when_opening_a_salon(int width, int height, string name)
    {
        await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
        });
        var page = await context.NewPageAsync();

        // 1. From the platform's home page, by the footer alone.
        (await page.GotoAsync($"{app.BaseUrl}/")).ShouldNotBeNull().Ok.ShouldBeTrue();
        await CheckAsync(page, "legal-home");
        foreach (var (link, path) in new[] { ("Privacy notice", "privacy"), ("Terms", "terms"), ("Data processing terms", "data-processing") })
        {
            await page.GetByTestId("footer-legal").GetByRole(AriaRole.Link, new() { Name = link, Exact = true }).ClickAsync();
            await page.ReachAsync($"**/{path}");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(link);
            await Assertions.Expect(page.GetByTestId("legal-contact")).ToContainTextAsync("Example Operator Ltd");
            await CheckAsync(page, $"legal-{path}");
        }

        // 2. Step one of opening a salon names the terms; they open beside the form.
        await page.GotoAsync($"{app.BaseUrl}/signup");
        await CheckAsync(page, "legal-signup-email");
        var email = $"owner@{Guid.NewGuid():N}.local";
        await page.GetByLabel("Your email").FillAsync(email);
        var terms = await context.RunAndWaitForPageAsync(() => page.GetByTestId("signup-agreement").GetByRole(AriaRole.Link).First.ClickAsync());
        await terms.ReachAsync("**/terms");
        await terms.CloseAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("signup-link-sent")).ToBeVisibleAsync();

        // 3. So does step two, the form behind the emailed link.
        var message = app.Emails.Messages.Last(m => m.To == email);
        await page.GotoAsync(app.BaseUrl + new Uri(LinkPattern().Match(message.TextBody ?? string.Empty).Value).PathAndQuery);
        await Assertions.Expect(page.GetByTestId("signup-agreement")).ToContainTextAsync("By opening a salon you agree to the terms");
        await CheckAsync(page, "legal-signup-form");

        // 4. In Polish, where words are longer.
        await page.GotoAsync($"{app.BaseUrl}/privacy?culture=pl-PL");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Informacja o prywatności");
        await CheckAsync(page, "legal-privacy-pl");

        async Task CheckAsync(IPage at, string screenshot)
        {
            (await at.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBeLessThanOrEqualTo(width);
            await at.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(KestrelAppFixture.ScreenshotDirectory, $"{screenshot}-{name}.png"), FullPage = true });
            var axe = await at.RunAxe();
            axe.Violations.ShouldBeEmpty(string.Join("; ", axe.Violations.Select(v => $"{v.Id}: {v.Help}")));
        }
    }

    [GeneratedRegex(@"https?://\S+/signup/salon\?token=\S+")]
    private static partial Regex LinkPattern();
}