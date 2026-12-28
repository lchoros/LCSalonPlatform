using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using NodaTime;
using NSubstitute;
using Salon.Web.Framework.ClientPortal;

namespace Salon.Tests.Unit.ClientPortal;

/// <summary>
/// The two halves of a trip to Google (ADR 0163): the state that travels and the cookie that stays. Only both together,
/// from the same trip, for the same salon and in time, let the trip end in a sign-in.
/// </summary>
public class GoogleSignInTicketsTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private readonly IClock _clock = Substitute.For<IClock>();
    private Instant _now = Instant.FromUtc(2026, 12, 28, 12, 0);
    private readonly GoogleSignInTickets _tickets;

    public GoogleSignInTicketsTests()
    {
        _clock.GetCurrentInstant().Returns(_ => _now);
        _tickets = new GoogleSignInTickets(new EphemeralDataProtectionProvider(), _clock);
    }

    [Fact]
    public void Both_halves_of_one_trip_finish_it_and_the_verifier_is_the_one_google_was_given_the_hash_of()
    {
        var (asked, cookie, header) = Begin(returnPath: "/book/abc/details?start=1", stay: true);

        var state = _tickets.Read(asked.State).ShouldNotBeNull();
        state.TenantId.ShouldBe(Studio);
        state.ReturnPath.ShouldBe("/book/abc/details?start=1");
        var trip = Take(cookie, state).ShouldNotBeNull();
        trip.StaySignedIn.ShouldBeTrue();
        trip.Nonce.ShouldBe(asked.Nonce);
        WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(trip.CodeVerifier))).ShouldBe(asked.CodeChallenge);
        trip.ToString().ShouldNotContain(trip.CodeVerifier);

        header.ShouldContain("path=/my-bookings/google;", Case.Insensitive);
        header.ShouldContain("httponly", Case.Insensitive);
        header.ShouldContain("secure", Case.Insensitive);
        header.ShouldContain("samesite=lax", Case.Insensitive);
        header.ShouldContain("max-age=600", Case.Insensitive);
        header.ShouldNotContain("domain=", Case.Insensitive);
    }

    [Fact]
    public void Halves_of_two_trips_do_not_fit_so_a_link_made_by_somebody_else_signs_nobody_in()
    {
        var mallory = Begin();
        var victim = Begin();

        Take(victim.Cookie, _tickets.Read(mallory.Asked.State)).ShouldBeNull();
        Take(null, _tickets.Read(mallory.Asked.State)).ShouldBeNull("no trip began in this browser");
        mallory.Asked.Nonce.ShouldNotBe(victim.Asked.Nonce);
    }

    [Fact]
    public void Another_salon_an_old_trip_and_a_changed_value_finish_nothing()
    {
        var (asked, cookie, _) = Begin();
        var state = _tickets.Read(asked.State).ShouldNotBeNull();

        Take(cookie, state, Guid.NewGuid()).ShouldBeNull("another salon");
        Take(cookie[..^4] + "AAAA", state).ShouldBeNull("edited cookie");
        Take(asked.State, state).ShouldBeNull("the state is no cookie");
        _tickets.Read(cookie).ShouldBeNull("nor the cookie a state");
        _tickets.Read(asked.State[..^4] + "AAAA").ShouldBeNull();
        _tickets.Read(null).ShouldBeNull();
        _tickets.Read("made-up").ShouldBeNull();

        _now += Duration.FromMinutes(10);
        Take(cookie, state).ShouldBeNull("too old");
        _tickets.Read(asked.State).ShouldNotBeNull("but it still says which salon to go back to").TenantId.ShouldBe(Studio);
    }

    [Fact]
    public void The_cookie_is_taken_away_whatever_the_answer()
    {
        var response = new DefaultHttpContext().Response;

        _tickets.Take(new DefaultHttpContext().Request, response, Studio, null).ShouldBeNull();

        response.Headers.SetCookie.ToString().ShouldStartWith(GoogleSignInTickets.CookieName + "=; expires=Thu, 01 Jan 1970");
    }

    [Fact]
    public void A_way_back_outside_the_booking_is_dropped()
        => _tickets.Read(Begin(returnPath: "https://evil.example/book").Asked.State).ShouldNotBeNull().ReturnPath.ShouldBeNull();

    private (GoogleSignInRequest Asked, string Cookie, string Header) Begin(string? returnPath = null, bool stay = false)
    {
        var response = new DefaultHttpContext().Response;
        var asked = _tickets.Begin(response, Studio, returnPath, stay);
        var header = response.Headers.SetCookie.ToString();
        return (asked, header.Split(';')[0][(GoogleSignInTickets.CookieName.Length + 1)..], header);
    }

    private GoogleSignInTrip? Take(string? cookie, GoogleSignInState? state, Guid? tenantId = null)
    {
        var context = new DefaultHttpContext();
        if (cookie is not null)
        {
            context.Request.Headers.Cookie = $"{GoogleSignInTickets.CookieName}={cookie}";
        }

        return _tickets.Take(context.Request, context.Response, tenantId ?? Studio, state);
    }
}