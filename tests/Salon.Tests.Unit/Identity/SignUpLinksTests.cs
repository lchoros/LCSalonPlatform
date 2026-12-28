using Microsoft.AspNetCore.DataProtection;
using Salon.Web.Framework.Identity;

namespace Salon.Tests.Unit.Identity;

/// <summary>The link that proves an email address before a salon is made, and the limits around it (ADR 0169).</summary>
public class SignUpLinksTests
{
    private const string Email = "owner@example.com";

    private readonly EphemeralDataProtectionProvider _keys = new();

    [Fact]
    public void A_link_gives_back_its_address_and_does_not_show_it()
    {
        var links = new SignUpLinks(_keys);

        var token = links.Create(Email);

        links.ReadEmail(token).ShouldBe(Email);
        token.ShouldNotContain("owner");
        token.ShouldMatch("^[A-Za-z0-9_-]+$", "it goes into an address as it is");
        links.Create(Email).ShouldNotBe(token);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("owner@example.com")]
    [InlineData("%%%")]
    public void Something_made_up_gives_nothing(string? token) => new SignUpLinks(_keys).ReadEmail(token).ShouldBeNull();

    [Fact]
    public void A_link_with_a_letter_changed_or_from_other_keys_gives_nothing()
    {
        var links = new SignUpLinks(_keys);
        var token = links.Create(Email);

        links.ReadEmail(token[..30] + (token[30] == 'A' ? 'B' : 'A') + token[31..]).ShouldBeNull();
        new SignUpLinks(new EphemeralDataProtectionProvider()).ReadEmail(token).ShouldBeNull();
    }

    [Fact]
    public void One_inbox_gets_three_links_however_it_is_typed_and_another_has_its_own_count()
    {
        using var limit = new SignUpEmailLimit();

        new[] { Email, " Owner@Example.com ", Email, Email }.Select(limit.TryTake).ShouldBe([true, true, true, false]);
        limit.TryTake("other@example.com").ShouldBeTrue();
    }

    [Fact]
    public void Both_steps_are_limited_without_any_setting()
    {
        var defaults = new SalonAuthenticationOptions();

        (defaults.SignUpLinkRateLimit.PermitLimit, defaults.SignUpLinkRateLimit.Window).ShouldBe((10, TimeSpan.FromHours(1)));
        (defaults.SignUpFormRateLimit.PermitLimit, defaults.SignUpFormRateLimit.Window).ShouldBe((30, TimeSpan.FromHours(1)));
    }
}