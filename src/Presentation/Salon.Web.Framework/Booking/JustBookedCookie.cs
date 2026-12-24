using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace Salon.Web.Framework.Booking;

/// <summary>
/// The visit this browser booked last (ADR 0151), so that going back to its details leads to the confirmation instead of
/// a second code. It holds the salon and the visit's id and nothing about the client, protected with Data Protection.
/// It only points: whether the visit still stands, and at which time, is asked of the salon each time.
/// </summary>
public interface IJustBookedCookie
{
    /// <summary>The visit booked last in this browser, or null when there is none, it is tampered with, or it belongs to another salon.</summary>
    Guid? Read(HttpRequest request, Guid tenantId);

    void Write(HttpResponse response, Guid tenantId, Guid appointmentId);

    /// <summary>Somebody else is booking on this device now.</summary>
    void Forget(HttpResponse response);
}

public sealed class JustBookedCookie(IDataProtectionProvider provider) : IJustBookedCookie
{
    public const string CookieName = "salon.booked";

    /// <summary>Long enough for a tab left open; after that a second attempt is refused by the diary itself.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    private const string Purpose = "Salon.Booking.JustBooked.v1";
    private const int GuidLength = 32;

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public Guid? Read(HttpRequest request, Guid tenantId)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            var payload = _protector.Unprotect(value);
            return payload.Length == 2 * GuidLength
                && Guid.TryParseExact(payload[..GuidLength], "N", out var salon) && salon == tenantId
                && Guid.TryParseExact(payload[GuidLength..], "N", out var appointmentId)
                ? appointmentId
                : null;
        }
        catch (CryptographicException)
        {
            // A cookie from before a key rotation, or one somebody edited: the details are simply shown.
            return null;
        }
    }

    public void Write(HttpResponse response, Guid tenantId, Guid appointmentId)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(CookieName, _protector.Protect($"{tenantId:N}{appointmentId:N}"), Options(response, Lifetime));
    }

    public void Forget(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(CookieName, Options(response, null));
    }

    private static CookieOptions Options(HttpResponse response, TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Secure = response.HttpContext.Request.IsHttps,
        Path = PublicBookingDefaults.BookPath,
        MaxAge = lifetime,
    };
}
