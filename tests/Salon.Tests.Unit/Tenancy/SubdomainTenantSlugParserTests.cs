using Microsoft.AspNetCore.Http;
using Salon.Web.Framework.Tenancy;

namespace Salon.Tests.Unit.Tenancy;

public class SubdomainTenantSlugParserTests
{
    private static readonly string[] BaseDomains = ["localhost", "salon.local"];

    [Theory]
    [InlineData("studio-20.localhost", "studio-20")]
    [InlineData("studio-20.localhost:5000", "studio-20")]
    [InlineData("Studio-20.LOCALHOST", "studio-20")]
    [InlineData("glam.salon.local", "glam")]
    public void Extracts_the_first_label_under_a_base_domain(string host, string expected)
    {
        SubdomainTenantSlugParser.TryGetSlug(new HostString(host), BaseDomains, out var slug).ShouldBeTrue();
        slug.ShouldBe(expected);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:5000")]
    [InlineData("www.localhost")]
    [InlineData("a.b.localhost")]
    [InlineData("salon.local")]
    [InlineData("evil.com")]
    [InlineData("notlocalhost")]
    [InlineData("")]
    public void Base_domain_itself_nested_labels_www_and_foreign_hosts_have_no_tenant(string host)
    {
        SubdomainTenantSlugParser.TryGetSlug(new HostString(host), BaseDomains, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("app.localhost")]
    [InlineData("APP.localhost:5000")]
    [InlineData("app.salon.local")]
    public void The_app_address_is_the_platform_never_a_salon(string host)
    {
        // app.bookleo.co.uk is where the app's own pages live (sign in to your salon, sign-up, the jobs dashboard), while
        // bookleo.co.uk itself is the product's website. No salon can be called "app" (TenantSlugRules).
        SubdomainTenantSlugParser.TryGetSlug(new HostString(host), BaseDomains, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("app.bookleo.example")]
    [InlineData("APP.Bookleo.Example:443")]
    public void A_host_named_in_the_host_map_belongs_to_its_salon(string host)
    {
        // ADR 0137: one exact host can stand for one salon, ahead of the base-domain rule (a host with two labels in front
        // of a base domain, or a base domain itself, would otherwise have no salon).
        var hosts = new Dictionary<string, string> { ["app.bookleo.example"] = "Booking24" };

        SubdomainTenantSlugParser.TryGetSlug(new HostString(host), ["bookleo.example"], hosts, out var slug).ShouldBeTrue();
        slug.ShouldBe("booking24");
    }

    [Fact]
    public void A_host_not_in_the_map_falls_back_to_the_base_domain_rule()
    {
        var hosts = new Dictionary<string, string> { ["app.bookleo.example"] = "booking24" };

        SubdomainTenantSlugParser.TryGetSlug(new HostString("glam.localhost"), BaseDomains, hosts, out var slug).ShouldBeTrue();
        slug.ShouldBe("glam");
        SubdomainTenantSlugParser.TryGetSlug(new HostString("localhost"), BaseDomains, hosts, out _).ShouldBeFalse();
    }
}