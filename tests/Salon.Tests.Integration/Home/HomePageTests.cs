using System.Net;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Home;

[Collection(SharedDatabase.Name)]
public class HomePageTests(SalonWebApplicationFactory factory)
{
    [Fact]
    public async Task Home_page_renders()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        html.ShouldContain("Bookleo");
        html.ShouldContain("<html lang=\"");
    }

    [Fact]
    public async Task The_app_address_shows_the_platform_s_page_and_the_way_to_a_salon_s_login()
    {
        // app.bookleo.co.uk answered 404 for everything: it was read as a salon called "app", which cannot exist.
        using var client = factory.ClientFor("app.localhost");

        var home = await client.GetAsync(new Uri("/", UriKind.Relative));
        home.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await home.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"find-salon-link\"");

        var signIn = await client.GetAsync(new Uri("/signin", UriKind.Relative));
        signIn.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_route_returns_404()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/does-not-exist", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_installed_app_is_called_Bookleo()
    {
        using var client = factory.CreateClient();

        var manifest = await client.GetStringAsync(new Uri("/manifest.webmanifest", UriKind.Relative));

        manifest.ShouldContain("\"name\": \"Bookleo\"");
        manifest.ShouldContain("\"short_name\": \"Bookleo\"");
    }
}