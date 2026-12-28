using NodaTime;
using Salon.Core.Identity;

namespace Salon.Tests.Unit.Identity;

/// <summary>The rules of a staff login link (ADR 0145): a long random secret kept only as its hash, an hour, once.</summary>
public class StaffLoginLinkRulesTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 23, 18, 0);

    [Fact]
    public void A_secret_is_43_url_safe_characters_and_never_the_same_twice()
    {
        var first = StaffLoginLinkRules.GenerateToken();
        var second = StaffLoginLinkRules.GenerateToken();

        first.Length.ShouldBe(StaffLoginLinkRules.TokenLength);
        StaffLoginLinkRules.LooksValid(first).ShouldBeTrue();
        second.ShouldNotBe(first);
    }

    [Fact]
    public void Only_the_hash_is_kept_and_it_is_the_same_for_the_same_secret()
    {
        var token = StaffLoginLinkRules.GenerateToken();

        var hash = StaffLoginLinkRules.Hash(token);

        hash.Length.ShouldBe(StaffLoginLink.TokenHashLength);
        hash.ShouldNotContain(token);
        StaffLoginLinkRules.Hash(token).ShouldBe(hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("0123456789012345678901234567890123456789+/=")]
    public void Text_that_cannot_be_a_secret_is_turned_away_before_the_database(string? token)
        => StaffLoginLinkRules.LooksValid(token).ShouldBeFalse();

    [Fact]
    public void A_reset_link_works_for_an_hour_and_not_after_it_was_used()
    {
        var link = StaffLoginLinkRules.NewReset(Guid.NewGuid(), Guid.NewGuid(), new string('a', 64), Now);

        StaffLoginLinkRules.Works(link, Now + Duration.FromMinutes(59)).ShouldBeTrue();
        StaffLoginLinkRules.Works(link, Now + Duration.FromHours(1)).ShouldBeFalse();

        link.UsedAt = Now + Duration.FromMinutes(5);
        StaffLoginLinkRules.Works(link, Now + Duration.FromMinutes(6)).ShouldBeFalse();
    }

    [Fact]
    public void An_invitation_works_for_seven_days_and_not_after_it_was_used()
    {
        var link = StaffLoginLinkRules.NewInvitation(Guid.NewGuid(), Guid.NewGuid(), new string('a', 64), Now);

        link.Purpose.ShouldBe(StaffLoginLinkPurpose.Invitation);
        StaffLoginLinkRules.Works(link, Now + Duration.FromDays(7) - Duration.FromSeconds(1)).ShouldBeTrue();
        StaffLoginLinkRules.Works(link, Now + Duration.FromDays(7)).ShouldBeFalse();

        link.UsedAt = Now + Duration.FromDays(1);
        StaffLoginLinkRules.Works(link, Now + Duration.FromDays(2)).ShouldBeFalse();
    }
}