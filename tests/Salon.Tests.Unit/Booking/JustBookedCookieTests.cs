using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Salon.Web.Framework.Booking;

namespace Salon.Tests.Unit.Booking;

/// <summary>The cookie behind the way back after a booking (ADR 0151): this browser only, protected, salon-scoped, ignored when it is not ours.</summary>
public class JustBookedCookieTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly Guid Visit = Guid.NewGuid();

    private readonly JustBookedCookie _cookie = new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Round_trips_the_visit_for_the_same_salon_only()
    {
        var request = RequestCarrying(Written());

        _cookie.Read(request, Studio).ShouldBe(Visit);
        _cookie.Read(request, Guid.NewGuid()).ShouldBeNull("written for Studio, read for another salon");
    }

    [Fact]
    public void The_cookie_lives_a_day_on_the_booking_pages_and_shows_nothing()
    {
        var header = Written();

        header.ShouldStartWith(JustBookedCookie.CookieName + "=");
        header.ShouldContain("httponly", Case.Insensitive);
        header.ShouldContain("samesite=lax", Case.Insensitive);
        header.ShouldContain("path=/book", Case.Insensitive);
        header.ShouldContain("max-age=86400", Case.Insensitive);
        header.Contains(Visit.ToString("N"), StringComparison.OrdinalIgnoreCase).ShouldBeFalse("the id is protected, never plain text");
    }

    [Fact]
    public void A_missing_or_tampered_cookie_reads_as_nothing()
    {
        _cookie.Read(new DefaultHttpContext().Request, Studio).ShouldBeNull("no cookie");
        _cookie.Read(RequestCarrying($"{JustBookedCookie.CookieName}=not-a-protected-value;"), Studio).ShouldBeNull("tampered");
    }

    [Fact]
    public void Forget_expires_the_cookie()
    {
        var context = new DefaultHttpContext();

        _cookie.Forget(context.Response);

        context.Response.Headers.SetCookie.ToString().ShouldContain("expires=", Case.Insensitive);
    }

    private string Written()
    {
        var context = new DefaultHttpContext();
        _cookie.Write(context.Response, Studio, Visit);
        return context.Response.Headers.SetCookie.ToString();
    }

    /// <summary>A request that sends back what the response set.</summary>
    private static HttpRequest RequestCarrying(string header)
    {
        var next = new DefaultHttpContext();
        next.Request.Headers.Cookie = header[..header.IndexOf(';', StringComparison.Ordinal)];
        return next.Request;
    }
}
