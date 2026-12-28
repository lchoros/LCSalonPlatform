using System.Net;
using NodaTime;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.ClientPortal;

/// <summary>"Send again" on the texted sign-in of "My bookings" (ADR 0166): the page never tells whether the number is a client's.</summary>
public partial class ClientPortalTests
{
    [Fact]
    public async Task The_sign_in_code_is_sent_again_only_to_a_client_and_the_page_is_the_same_for_anybody()
    {
        using var known = ClientOf(factory, HostA);
        using var unknown = ClientOf(factory, HostA);
        var pages = new List<string>();
        var paths = new List<string>();
        foreach (var (client, phone) in new[] { (known, Phone), (unknown, UnknownPhone) })
        {
            var path = (await RequestCodeAsync(client, phone)).Headers.Location!.OriginalString;
            await factory.LetTimePassAsync(_studio.Id, Duration.FromSeconds(61));
            var again = await PostCodeAsync(client, path + "/again", string.Empty, await GetAsync(client, path));
            again.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            again.Headers.Location!.OriginalString.ShouldStartWith(path);
            paths.Add(path);
            pages.Add(await GetAsync(client, again.Headers.Location!.OriginalString));
        }

        Shape(pages[0]).ShouldBe(Shape(pages[1]));
        pages[0].ShouldContain("We've sent a new code.");
        factory.Sms.Messages.Count(m => m.ToE164 == PhoneE164).ShouldBe(2);
        factory.Sms.Messages.ShouldNotContain(m => m.ToE164 == UnknownE164);
        (await RowsAsync(_studio.Id)).Count.ShouldBe(4, "both cost a code of the hour");
        (await PostCodeAsync(known, paths[0], factory.Sms.LastCodeFor(PhoneE164)!, pages[0])).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
    }
}