using System.Diagnostics;
using Microsoft.Playwright;
using Salon.Tests.E2E.Infrastructure;

namespace Salon.Tests.E2E.Booking;

/// <summary>Temporary, never merged: repeats the steps that fail on GitHub and always fails itself, so that its record is printed.</summary>
public class DayRowProbeE2ETests(KestrelAppFixture app) : IClassFixture<KestrelAppFixture>
{
    private const string Settle = "async () => { const row = document.querySelector('[data-testid=date-strip]'); let last = -1, same = 0; while (same < 8) { await new Promise(d => requestAnimationFrame(d)); same = row.scrollLeft === last ? same + 1 : 0; last = row.scrollLeft; } }";

    private const string Look = """
        () => {
            const r = document.querySelector('[data-testid=date-strip]'), days = [...r.querySelectorAll('[data-testid=day]')];
            const chosen = r.querySelector('[aria-current=date]'), b = r.getBoundingClientRect(), c = chosen?.getBoundingClientRect();
            const ok = !!c && c.left >= b.left - 1 && c.right <= b.right + 1;
            return (ok ? 'ok ' : 'BAD ') + JSON.stringify({ at: Math.round(performance.now()), chosen: days.indexOf(chosen), left: r.scrollLeft, w: r.clientWidth, sw: r.scrollWidth, inner: innerWidth, doc: document.documentElement.clientWidth, first: days[0].getAttribute('href').slice(-60), log: window.__log,
                files: performance.getEntriesByType('resource').filter(e => /booking-slots|\.css/.test(e.name)).map(e => [e.name.split('/').pop().slice(0, 20), Math.round(e.startTime), Math.round(e.responseEnd)]) });
        }
        """;

    private const string Record = """
        window.__log = [];
        const put = (k, v) => window.__log.push([Math.round(performance.now()), k, v]);
        const strip = () => document.querySelector('[data-testid=date-strip]');
        const state = () => { const r = strip(); return r ? [r.scrollLeft, r.clientWidth, r.scrollWidth, innerWidth] : null; };
        document.addEventListener('scroll', e => put('scroll', e.target.scrollLeft ?? -1), true);
        document.addEventListener('scrollsnapchange', e => put('snap', 1), true);
        for (const n of ['DOMContentLoaded', 'load', 'resize', 'pageshow', 'pagereveal']) addEventListener(n, () => put(n, state()));
        const d = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollLeft');
        Object.defineProperty(Element.prototype, 'scrollLeft', { configurable: true, get() { return d.get.call(this); }, set(v) { const s = [d.get.call(this), this.clientWidth, this.scrollWidth]; d.set.call(this, v); put('set', [v, d.get.call(this), ...s]); } });
        let frames = 0; const tick = () => { if (frames++ < 6) { put('frame', state()); requestAnimationFrame(tick); } }; requestAnimationFrame(tick);
        """;

    [Fact]
    public async Task Probe()
    {
        var id = await app.EnsureTenantAsync("studio-20", "Studio 20", [("Cut & blow-dry", 45, 45m), ("Full head colour", 90, 85m)]);
        await app.EnsureDemoStaffAsync(id);
        await app.UseDefaultSettingsAsync(id);
        var lines = new List<string>();
        int runs = 0, bad = 0, good = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(240))
        {
            foreach (var width in new[] { 360, 390, 412 })
            {
                await using var context = await app.Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = width, Height = 844 }, IsMobile = true, HasTouch = true });
                await context.AddInitScriptAsync(Record);
                var page = await context.NewPageAsync();
                await page.GotoAsync(app.TenantUrl("studio-20") + "/book");
                await page.GetByTestId("book-service").First.ClickAsync();
                await page.ReachAsync("**/book/*/staff");
                await page.ChooseAnyoneAsync();
                await page.EvaluateAsync(Settle);
                var later = (await page.GetByTestId("day").Nth(11).GetAttributeAsync("href"))!;
                var url = new Uri(new Uri(page.Url), later).ToString();
                await page.EvaluateAsync("() => { document.querySelector('[data-testid=date-strip]').scrollLeft += 10000; }");
                await page.EvaluateAsync(Settle);
                await page.GotoAsync(url);
                await page.EvaluateAsync(Settle);
                var seen = await page.EvaluateAsync<string>(Look);
                runs++;
                if (seen.StartsWith("BAD", StringComparison.Ordinal))
                {
                    bad++;
                    await Task.Delay(500);
                    lines.Add($"{width} {seen} || LATER {await page.EvaluateAsync<string>(Look)}");
                }
                else if (good++ < 3)
                {
                    lines.Add($"{width} {seen}");
                }
            }
        }

        Assert.Fail($"PROBE {bad} bad of {runs}\n" + string.Join("\n", lines.Take(12)));
    }
}