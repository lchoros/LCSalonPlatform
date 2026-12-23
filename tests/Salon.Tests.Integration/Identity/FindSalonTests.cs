using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Identity;

/// <summary>
/// "Sign in to your salon" on the platform's own address (ADR 0138): staff type their salon's address and are sent to
/// its sign-in, where the cookie belongs. An unknown, closed or malformed address gets one plain answer and no
/// redirect; on a salon's own address the page simply leads to that salon's sign-in.
/// </summary>
[Collection(SharedDatabase.Name)]
public class FindSalonTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string PlatformHost = "localhost";

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        await factory.CreateTenantAsync("studio-20", name: "Studio 20");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_platform_home_leads_staff_to_the_salon_sign_in()
    {
        using var client = factory.ClientFor(PlatformHost);

        var home = await GetOkAsync(client, "/");
        home.ShouldContain("href=\"/signin\"");
        home.ShouldContain("data-testid=\"find-salon-link\"");

        var page = await GetOkAsync(client, "/signin");
        page.ShouldContain("data-testid=\"find-salon-form\"");
        page.ShouldContain("name=\"salon\"");
        page.ShouldContain(".localhost", Case.Sensitive, "the form shows the rest of the address after the box");
        page.ShouldNotContain("data-testid=\"find-salon-not-found\"");
    }

    [Theory]
    [InlineData("studio-20")]
    [InlineData("Studio-20")]
    [InlineData("studio-20.localhost")]
    [InlineData("https://studio-20.localhost/book")]
    public async Task A_known_salon_sends_staff_to_its_own_sign_in(string typed)
    {
        using var client = factory.ClientFor(PlatformHost);

        var response = await client.GetAsync(new Uri($"/signin?salon={Uri.EscapeDataString(typed)}", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("https://studio-20.localhost/admin");
    }

    [Theory]
    [InlineData("nobody")]
    [InlineData("a")]
    [InlineData("evil.example.com")]
    [InlineData("studio--20")]
    public async Task An_unknown_or_malformed_address_is_answered_on_the_page(string typed)
    {
        using var client = factory.ClientFor(PlatformHost);

        var response = await client.GetAsync(new Uri($"/signin?salon={Uri.EscapeDataString(typed)}", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        html.ShouldContain("data-testid=\"find-salon-not-found\"");
        html.ShouldContain("data-testid=\"find-salon-form\"");
    }

    [Fact]
    public async Task A_closed_salon_is_not_offered()
    {
        await using (var scope = factory.CreateTenantScope(null))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var tenant = await db.Tenants.SingleAsync(t => t.Slug == "studio-20");
            tenant.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var client = factory.ClientFor(PlatformHost);

        var response = await client.GetAsync(new Uri("/signin?salon=studio-20", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"find-salon-not-found\"");
    }

    [Fact]
    public async Task On_a_salon_s_own_address_the_page_leads_to_that_salon_s_sign_in()
    {
        using var client = factory.ClientFor("studio-20.localhost");

        var response = await client.GetAsync(new Uri("/signin?salon=someone-else", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/admin");
    }

    [Fact]
    public async Task The_page_reads_in_polish_too()
    {
        using var client = factory.ClientFor(PlatformHost);

        var english = await GetOkAsync(client, "/signin?culture=en-GB");
        var polish = await GetOkAsync(client, "/signin?culture=pl-PL");

        english.ShouldContain("Sign in to your salon");
        polish.ShouldContain("Zaloguj się do swojego salonu");
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync();
    }
}