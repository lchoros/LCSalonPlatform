using System.Buffers.Text;
using NodaTime;
using Salon.Core.Clients;
using Salon.Services.ClientPortal;

namespace Salon.Tests.Unit.ClientPortal;

/// <summary>
/// A personal link to "My bookings" (ADR 0113): a long random secret kept only as its hash, alive for ninety days from
/// its last use, and a request for it that answers nobody anything.
/// </summary>
public class ClientAccessLinkRulesTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 8, 10, 0);

    [Fact]
    public void A_secret_is_32_random_bytes_written_url_safe_and_never_the_same_twice()
    {
        var secrets = Enumerable.Range(0, 500).Select(_ => ClientAccessLinkRules.GenerateToken()).ToList();

        secrets.Distinct(StringComparer.Ordinal).Count().ShouldBe(secrets.Count);
        foreach (var secret in secrets)
        {
            secret.Length.ShouldBe(ClientAccessLinkRules.TokenLength);
            secret.ShouldAllBe(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
            Base64Url.DecodeFromChars(secret).Length.ShouldBe(32);
            ClientAccessLinkRules.LooksValid(secret).ShouldBeTrue();
        }

        ClientAccessLinkRules.TokenBytes.ShouldBeGreaterThanOrEqualTo(32);
    }

    [Fact]
    public void Only_the_hash_is_kept_and_it_neither_shows_nor_depends_on_anything_but_the_secret()
    {
        var secret = ClientAccessLinkRules.GenerateToken();
        var other = ClientAccessLinkRules.GenerateToken();

        var hash = ClientAccessLinkRules.Hash(secret);

        hash.Length.ShouldBe(ClientAccessLink.TokenHashLength);
        hash.ShouldAllBe(c => char.IsAsciiDigit(c) || (c >= 'a' && c <= 'f'));
        hash.ShouldBe(ClientAccessLinkRules.Hash(secret), "the same secret is found again by its hash");
        hash.ShouldNotBe(ClientAccessLinkRules.Hash(other));
        hash.ShouldNotContain(secret, Case.Sensitive);
        hash.ShouldNotContain(secret[..10], Case.Sensitive);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOP")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ1")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNO+Q")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNO/Q")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNO=Q")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNO Q")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOóQ")]
    public void Anything_that_is_not_a_secret_of_the_right_shape_is_not_looked_up(string? token)
    {
        ClientAccessLinkRules.LooksValid(token).ShouldBeFalse();
    }

    [Fact]
    public void A_new_link_lives_ninety_days_and_each_use_starts_the_ninety_days_again()
    {
        ClientAccessLinkRules.Lifetime.ShouldBe(Duration.FromDays(90));
        var link = ClientAccessLinkRules.New(Guid.NewGuid(), Guid.NewGuid(), ClientAccessLinkRules.Hash(ClientAccessLinkRules.GenerateToken()), ClientAccessLinkKind.InMessage, Now);

        link.CreatedAt.ShouldBe(Now);
        link.LastUsedAt.ShouldBeNull();
        link.RevokedAt.ShouldBeNull();
        link.ExpiresAt.ShouldBe(Now + Duration.FromDays(90));
        ClientAccessLinkRules.Opens(link, Now + Duration.FromDays(90) - Duration.FromSeconds(1)).ShouldBeTrue();
        ClientAccessLinkRules.Opens(link, Now + Duration.FromDays(90)).ShouldBeFalse("ninety days to the second is over");

        var used = Now + Duration.FromDays(60);
        ClientAccessLinkRules.Use(link, used);

        link.LastUsedAt.ShouldBe(used);
        link.ExpiresAt.ShouldBe(used + Duration.FromDays(90));
        ClientAccessLinkRules.Opens(link, Now + Duration.FromDays(149)).ShouldBeTrue("sixty days in, then ninety more");
        ClientAccessLinkRules.Opens(link, Now + Duration.FromDays(150)).ShouldBeFalse();
    }

    [Fact]
    public void A_link_taken_back_never_opens_again()
    {
        var link = ClientAccessLinkRules.New(Guid.NewGuid(), Guid.NewGuid(), ClientAccessLinkRules.Hash(ClientAccessLinkRules.GenerateToken()), ClientAccessLinkKind.Asked, Now);

        link.RevokedAt = Now + Duration.FromMinutes(1);

        ClientAccessLinkRules.Opens(link, Now + Duration.FromMinutes(2)).ShouldBeFalse();
        ClientAccessLinkRules.Opens(link, Now).ShouldBeFalse("taken back is taken back, whenever it is asked");
    }

    [Theory]
    [InlineData(true, true, true, true, 0, LinkDelivery.Sent)]
    [InlineData(true, true, true, true, 2, LinkDelivery.Sent)]
    [InlineData(true, true, true, true, 3, LinkDelivery.TooManyRequests)]
    [InlineData(false, false, false, true, 0, LinkDelivery.NotFound)]
    [InlineData(true, false, true, true, 0, LinkDelivery.NoEmail)]
    [InlineData(true, true, false, true, 0, LinkDelivery.CannotSignIn)]
    [InlineData(true, true, true, false, 0, LinkDelivery.EmailsOff)]
    public void Only_a_known_client_with_an_email_who_can_sign_in_and_has_not_asked_too_often_is_sent_a_link(
        bool found, bool hasEmail, bool canSignIn, bool emailsOn, int askedLately, LinkDelivery expected)
    {
        ClientAccessLinkRules.Delivery(found, hasEmail, canSignIn, emailsOn, askedLately).ShouldBe(expected);
    }

    [Fact]
    public void Asking_for_the_link_answers_nothing_so_the_page_cannot_tell_a_client_from_a_stranger()
    {
        // The service's answer is a plain task: there is no value from which a caller could learn whether anyone matched.
        typeof(IClientAccessLinkService).GetMethod(nameof(IClientAccessLinkService.RequestAsync))!.ReturnType.ShouldBe(typeof(Task));
        ClientAccessLinkRules.MaxAskedPerWindow.ShouldBe(3);
        ClientAccessLinkRules.AskedWindow.ShouldBe(Duration.FromHours(1));
    }

    [Fact]
    public void The_address_of_a_link_is_under_my_bookings_and_the_short_one_is_short()
    {
        var secret = ClientAccessLinkRules.GenerateToken();

        ClientAccessLinkPaths.LinkPath(secret).ShouldBe("/my-bookings/link/" + secret);
        ClientAccessLinkPaths.ShortPath(secret).ShouldBe("/m/" + secret);
    }
}