using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Salon.Web.Framework.Booking;

namespace Salon.Tests.Unit.Booking;

/// <summary>The cookie that holds an address a client has just proven (ADR 0153): this browser only, protected, salon-scoped, ignored when it is not ours.</summary>
public class ProvenEmailCookieTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly ProvenEmail Proven = new("olivia@example.com", true);

    private readonly ProvenEmailCookie _cookie = new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Round_trips_the_address_for_the_same_salon_only()
    {
        var request = RequestCarrying(Written());

        _cookie.Read(request, Studio).ShouldBe(Proven);
        _cookie.Read(request, Guid.NewGuid()).ShouldBeNull("written for Studio, read for another salon");
    }

    [Fact]
    public void The_cookie_lives_half_an_hour_on_the_booking_pages_and_shows_nothing()
    {
        var header = Written();

        header.ShouldStartWith(ProvenEmailCookie.CookieName + "=");
        header.ShouldContain("httponly", Case.Insensitive);
        header.ShouldContain("samesite=lax", Case.Insensitive);
        header.ShouldContain("path=/book", Case.Insensitive);
        header.ShouldContain("max-age=1800", Case.Insensitive);
        header.Contains("olivia", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("the address is protected, never plain text");
    }

    [Fact]
    public void A_missing_or_tampered_cookie_reads_as_nothing()
    {
        _cookie.Read(new DefaultHttpContext().Request, Studio).ShouldBeNull("no cookie");
        _cookie.Read(RequestCarrying($"{ProvenEmailCookie.CookieName}=not-a-protected-value;"), Studio).ShouldBeNull("tampered");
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
        _cookie.Write(context.Response, Studio, Proven);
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