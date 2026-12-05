using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using NodaTime;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;

namespace Salon.Tests.Unit.ClientPortal;

/// <summary>
/// The client's own cookie (ADR 0083): sealed, bound to one salon and to the client's pages, alive for thirty idle
/// minutes and twelve hours at most, and nothing that was not sealed for this purpose is ever read as a session.
/// </summary>
public class ClientPortalSessionCookieTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly Guid Olivia = Guid.NewGuid();
    private static readonly Instant SignedInAt = Instant.FromUtc(2026, 11, 20, 10, 0);

    private readonly EphemeralDataProtectionProvider _keys = new();
    private readonly MovableClock _clock = new(SignedInAt);
    private readonly ClientPortalSessionCookie _cookie;

    public ClientPortalSessionCookieTests() => _cookie = new ClientPortalSessionCookie(_keys, _clock);

    [Fact]
    public void A_started_session_reads_back_for_the_same_salon_with_the_instant_it_began()
    {
        var request = Started();

        _cookie.Read(request, Studio).ShouldBe(new ClientPortalSession(Studio, Olivia, SignedInAt));
    }

    [Fact]
    public void The_cookie_is_http_only_secure_lax_host_only_bound_to_the_clients_pages_and_has_no_date()
    {
        var context = new DefaultHttpContext();
        _cookie.Start(context.Response, Studio, Olivia);

        var header = context.Response.Headers.SetCookie.ToString();

        header.ShouldStartWith(ClientPortalDefaults.CookieName + "=");
        header.ShouldContain("httponly", Case.Insensitive);
        header.ShouldContain("secure", Case.Insensitive);
        header.ShouldContain("samesite=lax", Case.Insensitive);
        header.ShouldContain("path=/my-bookings", Case.Insensitive);
        header.ShouldNotContain("domain=", Case.Insensitive);
        header.ShouldNotContain("expires=", Case.Insensitive);
        header.ShouldNotContain("max-age=", Case.Insensitive);
        header.ShouldNotContain(Olivia.ToString(), Case.Insensitive, "the card's id is sealed, never plain text");
        header.ShouldNotContain(Studio.ToString(), Case.Insensitive);
    }

    [Fact]
    public void Another_salon_a_missing_cookie_and_a_made_up_value_read_as_nothing()
    {
        var request = Started();

        _cookie.Read(request, Guid.NewGuid()).ShouldBeNull("started for Studio, read for another salon");
        _cookie.Read(new DefaultHttpContext().Request, Studio).ShouldBeNull("no cookie");
        _cookie.Read(RequestWith("not-a-protected-value"), Studio).ShouldBeNull("made up");
        _cookie.Read(RequestWith(string.Empty), Studio).ShouldBeNull("empty");
    }

    [Fact]
    public void A_value_sealed_for_another_purpose_or_with_another_key_is_not_a_session()
    {
        // The returning-client cookie (ADR 0014) is sealed by the same key ring under its own purpose.
        var prefill = new DefaultHttpContext();
        new ReturningClientCookie(_keys).Write(prefill.Response, new ReturningClient(Studio, "Olivia", "Brown", "07700 900123", null));
        var prefillValue = ValueOf(prefill.Response);

        _cookie.Read(RequestWith(prefillValue), Studio).ShouldBeNull("sealed for the booking form's prefill");

        // The same payload shape, sealed under the staff cookie's kind of purpose.
        var foreign = _keys.CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Cookies", "v2")
            .Protect($$"""{"T":"{{Studio}}","C":"{{Olivia}}","I":{{SignedInAt.ToUnixTimeTicks()}},"S":{{SignedInAt.ToUnixTimeTicks()}}}""");
        _cookie.Read(RequestWith(foreign), Studio).ShouldBeNull("sealed for another purpose");

        var otherRing = new DefaultHttpContext();
        new ClientPortalSessionCookie(new EphemeralDataProtectionProvider(), _clock).Start(otherRing.Response, Studio, Olivia);
        _cookie.Read(RequestWith(ValueOf(otherRing.Response)), Studio).ShouldBeNull("sealed with keys that are not ours");
    }

    [Fact]
    public void Thirty_idle_minutes_end_the_session()
    {
        var request = Started();

        _clock.Now = SignedInAt + Duration.FromMinutes(30) - Duration.FromSeconds(1);
        _cookie.Read(request, Studio).ShouldNotBeNull("a second short of the limit");

        _clock.Now = SignedInAt + Duration.FromMinutes(30);
        _cookie.Read(request, Studio).ShouldBeNull("thirty minutes without a visit");
    }

    [Fact]
    public void Coming_back_moves_the_idle_limit_and_never_the_twelve_hours()
    {
        var request = Started();
        var session = _cookie.Read(request, Studio).ShouldNotBeNull();

        // A visit every 25 minutes keeps the session going, and it still began when the code was entered.
        var steps = 0;
        while (_clock.Now + Duration.FromMinutes(25) < SignedInAt + ClientPortalDefaults.AbsoluteLifetime)
        {
            _clock.Now += Duration.FromMinutes(25);
            var seen = new DefaultHttpContext();
            _cookie.Slide(seen.Response, session);
            request = RequestWith(ValueOf(seen.Response));
            session = _cookie.Read(request, Studio).ShouldNotBeNull($"after {++steps} visits");
            session.IssuedAt.ShouldBe(SignedInAt);
        }

        steps.ShouldBe(28);
        _clock.Now = SignedInAt + ClientPortalDefaults.AbsoluteLifetime;
        _cookie.Read(request, Studio).ShouldBeNull("twelve hours after the code, however recently it was used");
    }

    [Fact]
    public void A_cookie_from_the_future_is_not_ours()
    {
        var request = Started();

        _clock.Now = SignedInAt - Duration.FromSeconds(30);
        _cookie.Read(request, Studio).ShouldNotBeNull("two hosts may disagree by a moment");

        _clock.Now = SignedInAt - Duration.FromMinutes(2);
        _cookie.Read(request, Studio).ShouldBeNull();
    }

    [Fact]
    public void Clear_expires_the_cookie_on_the_path_it_was_set_for()
    {
        var context = new DefaultHttpContext();

        _cookie.Clear(context.Response);

        var header = context.Response.Headers.SetCookie.ToString();
        header.ShouldStartWith(ClientPortalDefaults.CookieName + "=;");
        header.ShouldContain("expires=", Case.Insensitive);
        header.ShouldContain("path=/my-bookings", Case.Insensitive);
    }

    [Fact]
    public void The_lifetimes_are_thirty_minutes_and_twelve_hours()
    {
        ClientPortalDefaults.IdleLifetime.ShouldBe(Duration.FromMinutes(30));
        ClientPortalDefaults.AbsoluteLifetime.ShouldBe(Duration.FromHours(12));
        ClientPortalDefaults.CookieName.ShouldNotBe("salon.auth");
    }

    [Fact]
    public void One_cookie_for_the_clients_pages_and_one_for_the_booking_flow_with_the_same_value_and_nowhere_else()
    {
        var context = new DefaultHttpContext();
        _cookie.Start(context.Response, Studio, Olivia);

        var lines = context.Response.Headers.SetCookie.ToArray();

        lines.Length.ShouldBe(2);
        lines[0].ShouldNotBeNull().ShouldContain("path=/my-bookings;", Case.Insensitive);
        lines[1].ShouldNotBeNull().ShouldContain("path=/book;", Case.Insensitive);
        lines[0]!.Split(';')[0].ShouldBe(lines[1]!.Split(';')[0]);
        ClientPortalDefaults.CookiePaths.ShouldBe(["/my-bookings", "/book"], "never the root: the staff pages are not sent a client's cookie");
    }

    [Fact]
    public void A_remembered_session_outlives_the_browser_for_ninety_days_from_the_code_and_no_longer()
    {
        var context = new DefaultHttpContext();
        _cookie.Start(context.Response, Studio, Olivia, remember: true);
        var request = RequestWith(ValueOf(context.Response));

        // The browser is told the date; it is the code's instant plus ninety days, on both cookies.
        var expected = (SignedInAt + Duration.FromDays(90)).ToDateTimeOffset().ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers.SetCookie.ToArray().ShouldAllBe(line => line!.Contains("expires=" + expected, StringComparison.OrdinalIgnoreCase));

        // Weeks without a visit do not end it; the ninetieth day does, whatever the cookie's date says.
        _clock.Now = SignedInAt + Duration.FromDays(45);
        var session = _cookie.Read(request, Studio).ShouldNotBeNull("no idle limit when the client asked to stay signed in");
        session.ShouldBe(new ClientPortalSession(Studio, Olivia, SignedInAt, Remembered: true));

        // Coming back keeps it remembered and never moves the day it ends.
        var seen = new DefaultHttpContext();
        _cookie.Slide(seen.Response, session);
        seen.Response.Headers.SetCookie.ToArray().ShouldAllBe(line => line!.Contains("expires=" + expected, StringComparison.OrdinalIgnoreCase));
        request = RequestWith(ValueOf(seen.Response));

        _clock.Now = SignedInAt + Duration.FromDays(90) - Duration.FromSeconds(1);
        _cookie.Read(request, Studio).ShouldNotBeNull("a second short of ninety days");
        _clock.Now = SignedInAt + Duration.FromDays(90);
        _cookie.Read(request, Studio).ShouldBeNull("ninety days after the code");
        ClientPortalDefaults.RememberedLifetime.ShouldBe(Duration.FromDays(90));
    }

    [Fact]
    public void A_session_that_was_not_asked_to_be_remembered_is_not()
    {
        _cookie.Read(Started(), Studio).ShouldNotBeNull().Remembered.ShouldBeFalse();

        _clock.Now = SignedInAt + Duration.FromHours(13);
        _cookie.Read(Started(SignedInAt), Studio).ShouldBeNull("the twelve hours still hold for it");
    }

    [Fact]
    public void Clear_expires_both_cookies()
    {
        var context = new DefaultHttpContext();

        _cookie.Clear(context.Response);

        var lines = context.Response.Headers.SetCookie.ToArray();
        lines.Length.ShouldBe(2);
        lines.ShouldAllBe(line => line!.StartsWith(ClientPortalDefaults.CookieName + "=;", StringComparison.Ordinal));
        lines.ShouldContain(line => line!.Contains("path=/book;", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("/book")]
    [InlineData("/book/0193a3a0-0000-7000-8000-000000000001/details?start=2026-12-02T10%3A00%3A00Z&staff=0193a3a0-0000-7000-8000-000000000002&also=a%2Cb&with=any")]
    [InlineData("/book?category=hair")]
    public void A_way_back_into_the_booking_flow_is_kept(string path)
    {
        ClientPortalDefaults.SafeReturn(path).ShouldBe(path);
        ClientPortalDefaults.WithReturn("/my-bookings/sign-in", path).ShouldBe("/my-bookings/sign-in?return=" + Uri.EscapeDataString(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.example/book")]
    [InlineData("//evil.example/book")]
    [InlineData("/book//evil.example")]
    [InlineData("/book/..//evil.example")]
    [InlineData("/book/../admin")]
    [InlineData("/book\\evil")]
    [InlineData("/bookings")]
    [InlineData("/admin")]
    [InlineData("/my-bookings")]
    [InlineData("book/1")]
    [InlineData("/book/a b")]
    [InlineData("/book/\r\nSet-Cookie: x=y")]
    [InlineData("/book/café")]
    public void Any_other_way_back_is_dropped(string? path)
    {
        ClientPortalDefaults.SafeReturn(path).ShouldBeNull();
        ClientPortalDefaults.WithReturn("/my-bookings/sign-in", path).ShouldBe("/my-bookings/sign-in");
    }

    [Fact]
    public void A_way_back_longer_than_an_address_of_ours_is_dropped()
        => ClientPortalDefaults.SafeReturn("/book/" + new string('a', ClientPortalDefaults.ReturnMaxLength)).ShouldBeNull();

    private HttpRequest Started(Instant? at = null)
    {
        if (at is { } instant)
        {
            var then = _clock.Now;
            _clock.Now = instant;
            try
            {
                return Started();
            }
            finally
            {
                _clock.Now = then;
            }
        }

        return StartedNow();
    }

    private HttpRequest StartedNow()
    {
        var context = new DefaultHttpContext();
        _cookie.Start(context.Response, Studio, Olivia);
        return RequestWith(ValueOf(context.Response));
    }

    private static string ValueOf(HttpResponse response)
    {
        var header = response.Headers.SetCookie.ToString();
        var pair = header[..header.IndexOf(';', StringComparison.Ordinal)];
        return pair[(pair.IndexOf('=', StringComparison.Ordinal) + 1)..];
    }

    private static HttpRequest RequestWith(string value)
    {
        var next = new DefaultHttpContext();
        next.Request.Headers.Cookie = $"{ClientPortalDefaults.CookieName}={value}";
        return next.Request;
    }

    private sealed class MovableClock(Instant start) : IClock
    {
        public Instant Now { get; set; } = start;

        public Instant GetCurrentInstant() => Now;
    }
}