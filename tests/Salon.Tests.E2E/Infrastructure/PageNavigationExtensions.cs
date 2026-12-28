using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>
/// Waiting for a navigation without the race in <c>page.WaitForURLAsync</c>: when the URL already matches, Playwright
/// then waits for a <c>load</c> event, and on a cold process (the first run after a build, so every CI run) that event
/// can fire between its "already loaded?" check and its subscription. The wait then sees only <c>networkidle</c> and
/// times out after 30 s although the page is there. These helpers poll the URL and ask the document itself whether it
/// has finished loading, so there is no event to miss.
/// </summary>
public static class PageNavigationExtensions
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    /// <summary>Waits until the page is at a URL matching <paramref name="glob"/> (<c>*</c> stays inside a path segment, <c>**</c> crosses them, everything else is literal) and has finished loading.</summary>
    public static Task ReachAsync(this IPage page, string glob)
    {
        ArgumentNullException.ThrowIfNull(glob);
        var pattern = GlobToRegex(glob);
        return page.ReachAsync(pattern.IsMatch, glob);
    }

    /// <summary>Waits until the page is at a URL accepted by <paramref name="matches"/> and has finished loading.</summary>
    public static Task ReachAsync(this IPage page, Func<string, bool> matches) => page.ReachAsync(matches, "the expected URL");
    /// <summary>
    /// Waits until the booking's time page has finished changing in place (ADR 0094, stage 6): what was fetched has
    /// arrived and has come up from pale. For a tap that keeps the address pattern a walk is not waiting for.
    /// </summary>
    public static Task SettleBookingAsync(this IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.WaitForFunctionAsync("() => !document.querySelector('[data-booking][aria-busy]') && !document.getAnimations().some(a => a.playState === 'running' && (a.effect?.target?.closest?.('[data-booking]') || (a.effect?.pseudoElement ?? '').startsWith('::view-transition')))");
    }


    /// <summary>
    /// Answers "who with" with "anyone available" and waits for the time page: on the staff step that follows the
    /// service (ADR 0104), and in the time page's own sheet where an answer is still owed there (more than one person
    /// offers the service; ADR 0094, stages 3 and 6). Where one person offers the service there is no question and
    /// this does nothing.
    /// </summary>
    public static async Task ChooseAnyoneAsync(this IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        while (IsStaffStep(page.Url))
        {
            var at = page.Url;
            await page.GetByTestId("staff-step-any").ClickAsync();
            await page.ReachAsync(url => url != at);
        }

        if (await page.GetByTestId("staff-required").CountAsync() == 0)
        {
            return;
        }

        await page.GetByTestId("change-staff").ClickAsync();
        await page.GetByTestId("staff-any").ClickAsync();
        await page.ReachAsync(url => url.Contains("staff=any", StringComparison.Ordinal));
    }

    /// <summary>
    /// Taps a free time on a phone, counted from the first; the last one when the day has fewer left. Late in the day it
    /// may be under a closed Morning, Afternoon or Evening tab, which a client opens first.
    /// </summary>
    public static async Task TapSlotAsync(this IPage page, int index)
    {
        ArgumentNullException.ThrowIfNull(page);
        var slots = page.GetByTestId("slot");
        await slots.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        var slot = slots.Nth(Math.Min(index, await slots.CountAsync() - 1));
        if (!await slot.IsVisibleAsync())
        {
            var part = await slot.EvaluateAsync<string>("e => e.closest('[data-part]').dataset.part");
            await page.Locator($"label[for='slot-part-{part}']").TapAsync();
        }

        await slot.TapAsync();
    }

    /// <summary>Whether the address is a booking's staff step (ADR 0104), <c>/book/{service}/staff</c>, whatever its query.</summary>
    public static bool IsStaffStep(string url) => new Uri(url).AbsolutePath.EndsWith("/staff", StringComparison.Ordinal);

    /// <summary>
    /// The time page the staff step at <paramref name="url"/> leads to, without the answer it asks for: the address a
    /// message's "a time came up" link, or one written before the staff step, carries (ADR 0104).
    /// </summary>
    public static string WithoutStaffStep(string url)
    {
        var uri = new Uri(url);
        return uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath[..^"/staff".Length] + uri.Query;
    }

    /// <summary>The regular expression equivalent of a Playwright-style URL glob, anchored at both ends.</summary>
    public static Regex GlobToRegex(string glob)
    {
        ArgumentNullException.ThrowIfNull(glob);
        var pattern = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            if (glob[i] != '*')
            {
                pattern.Append(Regex.Escape(glob[i].ToString()));
                continue;
            }

            var crossesSegments = i + 1 < glob.Length && glob[i + 1] == '*';
            pattern.Append(crossesSegments ? ".*" : "[^/]*");
            if (crossesSegments)
            {
                i++;
            }
        }

        return new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant);
    }

    private static async Task ReachAsync(this IPage page, Func<string, bool> matches, string description)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(matches);

        var waited = Stopwatch.StartNew();
        while (!matches(page.Url))
        {
            if (waited.Elapsed > Timeout)
            {
                throw new TimeoutException($"The page did not reach {description} within {Timeout.TotalSeconds:F0} s; it is at {page.Url}.");
            }

            await Task.Delay(PollInterval);
        }

        // Evaluated inside the page, and re-evaluated by Playwright if a navigation replaces the document meanwhile.
        // The page also has to have finished arriving: where the browser cross-fades between pages (ADR 0092) a
        // screenshot or an axe pass taken during the fade sees two pages at once.
        // The booking's time page also changes in place (ADR 0094, stage 6): wait until what was fetched has arrived
        // and has finished coming up from pale. A list swaps the part that changed (ADR 0103): the address can already
        // match (back, forward, a pattern that also fits the view before) while the new view is still on its way, and
        // what it replaced comes up from pale: axe reading a row mid-fade measures a contrast that is not there.
        await page.WaitForFunctionAsync("() => document.readyState === 'complete' && !document.querySelector('[data-booking][aria-busy]') && !document.querySelector('main[aria-busy]') && !document.getAnimations().some(a => a.effect?.pseudoElement?.startsWith('::view-transition') || (a.playState === 'running' && a.effect?.target?.closest?.('[data-booking], [data-swap-arrived]')))");
    }

    /// <summary>
    /// Opens an admin menu destination the way a person does (ADR 0080): on a phone the menu lives in the drawer
    /// behind the hamburger, on a desk the sidebar is simply there.
    /// </summary>
    public static async Task OpenNavAsync(this IPage page, string navTestId)
    {
        var hamburger = page.GetByTestId("open-menu");
        if (await hamburger.IsVisibleAsync())
        {
            await hamburger.ClickAsync();
        }

        await page.GetByTestId(navTestId).ClickAsync();
    }

    /// <summary>
    /// The step between a visit's link and its page for a client who is signed in nowhere (ADR 0154): asks for the code
    /// and types the one texted to <paramref name="phoneE164"/>. Ends on the page the link was for.
    /// </summary>
    public static async Task ProveVisitByTextAsync(this IPage page, KestrelAppFixture app, string phoneE164)
    {
        await page.ReachAsync("**/book/mine/*");
        await page.GetByTestId("owner-send").ClickAsync();
        await Microsoft.Playwright.Assertions.Expect(page.GetByTestId("owner-code-form")).ToBeVisibleAsync();
        await page.GetByTestId("code").FillAsync(app.Sms.LastCodeFor(phoneE164).ShouldNotBeNull());
        await page.GetByTestId("submit-code").ClickAsync();
    }
}