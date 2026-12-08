using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// The host asks every POST, PUT, PATCH and DELETE for the anti-forgery token, whether or not its action remembers to
/// say so; the two places that opt out are named in <c>AntiForgeryOptOutTests</c> (architecture) and proven to work
/// without a token by the booking API's and the webhook's own tests.
/// </summary>
[Collection(SharedDatabase.Name)]
public class AntiForgeryByDefaultTests(SalonWebApplicationFactory factory)
{
    [Fact]
    public void Every_unsafe_request_asks_for_the_token_unless_its_controller_opts_out()
    {
        var filters = factory.Services.GetRequiredService<IOptions<MvcOptions>>().Value.Filters;

        filters.ShouldContain(filter => filter is AutoValidateAntiforgeryTokenAttribute);
    }
}