using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Booking;

/// <summary>Without text codes (ADR 0149) the waitlist's code goes by email too, and the address is required for it.</summary>
public partial class PublicWaitlistTests
{
    [Fact]
    public async Task Without_text_codes_the_waitlist_code_goes_by_email()
    {
        await SwitchAsync(_studio.Id, on: true);
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextCodes"] = "false" })));
        using var visitor = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{HostA}") });
        var emails = host.Services.GetRequiredService<RecordingEmailSender>();

        var form = await GetAsync(visitor, FormPath);
        form.ShouldContain("We email you a code to check the address is yours.");
        var blank = Fields();
        blank["Email"] = string.Empty;
        var refused = await PostFormAsync(visitor, blank, FormPath);
        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await HtmlAsync(refused)).ShouldContain("Enter your email address: we email you a code to confirm.");

        var start = await PostFormAsync(visitor, Fields(), FormPath);

        start.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var verifyPath = start.Headers.Location!.OriginalString;
        var email = emails.Messages.ShouldHaveSingleItem();
        email.To.ShouldBe("olivia@example.test");
        host.Services.GetRequiredService<RecordingSmsSender>().Messages.ShouldBeEmpty();
        var page = await GetAsync(visitor, verifyPath);
        page.ShouldContain("We've emailed a 6-digit code to o•••@example.test.");
        page.ShouldContain("Enter the code we emailed you");
        page.ShouldNotContain("texted");

        var done = await PostCodeAsync(visitor, verifyPath, WaitlistCode().Match(email.TextBody!).Value, page);

        done.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await CountAsync(_studio.Id)).ShouldBe((1, 1));
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex WaitlistCode();
}