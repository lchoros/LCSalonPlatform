using System.Net;
using NodaTime;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.ClientPortal;

/// <summary>"Send again" while an account is made or a password forgotten (ADR 0166): for the emailed and for the texted code.</summary>
public partial class ClientPasswordTests
{
    [Theory]
    [InlineData(AccountPath)]
    [InlineData(ForgotPath)]
    public async Task The_emailed_code_can_be_sent_again_alike_for_everybody_and_the_earlier_one_still_proves(string path)
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        const string back = "/book?staff=any";
        using var known = Browser();
        using var unknown = Browser();
        var pages = new List<string>();
        foreach (var (browser, email) in new[] { (unknown, "o.nobody@example.com"), (known, Olivia) })
        {
            var codePath = await AskAsync(browser, email, path);
            await factory.LetTimePassAsync(_studio.Id, Duration.FromSeconds(61));
            var again = await PostAsync(browser, codePath + "/again", await GetAsync(browser, codePath), new() { ["return"] = back });
            again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{codePath}?return={Uri.EscapeDataString(back)}");
            pages.Add(await GetAsync(browser, again.Headers.Location!.OriginalString));
        }

        Neutral(pages[0]).ShouldBe(Neutral(pages[1]));
        pages[1].ShouldContain("We've sent a new code.");
        Emails().Count.ShouldBe(4);
        var proved = await PostAsync(known, _lastCodePage!, pages[1], new() { ["Code"] = SixDigits().Match(Emails().First(m => m.To == Olivia).TextBody!).Value });
        proved.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(ChoosePath);
        (await GetAsync(known, ChoosePath)).ShouldContain("This is the account of Olivia Brown.");
    }

    [Fact]
    public async Task The_texted_code_can_be_sent_again_only_in_the_browser_that_proved_the_address()
    {
        await CardAsync("Olivia", OliviaPhone, null);
        using var browser = Browser();
        using var stranger = Browser();
        var form = await ProveAsync(browser, Olivia);
        var codePath = (await PostAsync(browser, ChoosePath, form, NewClient())).Headers.Location!.OriginalString;
        var page = await GetAsync(browser, codePath);
        page.ShouldContain("data-testid=\"send-again\"");
        await factory.LetTimePassAsync(_studio.Id, Duration.FromSeconds(61));

        var refused = await PostAsync(stranger, codePath + "/again", await GetAsync(stranger, AccountPath), []);
        refused.Headers.Location!.OriginalString.ShouldBe(AccountPath);
        Sms().Count.ShouldBe(1, "a text costs the salon money");

        (await PostAsync(browser, codePath + "/again", page, [])).Headers.Location!.OriginalString.ShouldBe(codePath);
        Sms().Count.ShouldBe(2);
        (await PostAsync(browser, codePath, page, new() { ["Code"] = SixDigits().Match(Sms()[0].Body).Value })).Headers.Location!.OriginalString.ShouldBe(ChoosePath);
        (await GetAsync(browser, ChoosePath)).ShouldNotContain("name=\"Phone\"");
    }
}