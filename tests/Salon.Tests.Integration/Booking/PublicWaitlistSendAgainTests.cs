using System.Net;
using NodaTime;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>"Send again" on the waitlist's code page (ADR 0166): what was typed on the form is kept, and either code joins once.</summary>
public partial class PublicWaitlistTests
{
    [Fact]
    public async Task The_waitlist_code_can_be_sent_again_and_the_earlier_one_still_joins()
    {
        await SwitchAsync(_studio.Id, on: true);
        using var visitor = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{HostA}") });
        var verifyPath = (await PostFormAsync(visitor, Fields(note: "Mornings only"), FormPath)).Headers.Location!.OriginalString;
        var first = factory.Sms.LastCodeFor(PhoneE164).ShouldNotBeNull();
        var page = await GetAsync(visitor, verifyPath);
        page.ShouldContain("data-testid=\"send-again\"");
        await factory.LetTimePassAsync(_studio.Id, Duration.FromSeconds(61));
        var sentBefore = factory.Sms.Messages.Count;

        var again = await PostCodeAsync(visitor, verifyPath + "/again", string.Empty, page);

        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(verifyPath);
        factory.Sms.Messages.Count.ShouldBe(sentBefore + 1);
        var after = await GetAsync(visitor, verifyPath);
        after.ShouldContain("We've sent a new code.");
        (await PostCodeAsync(visitor, verifyPath, first, after)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await CountAsync(_studio.Id)).ShouldBe((1, 1));
    }
}