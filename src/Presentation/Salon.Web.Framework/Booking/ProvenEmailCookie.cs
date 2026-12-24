using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace Salon.Web.Framework.Booking;

/// <summary>
/// The email address a new client has just proven with a code (ADR 0153), kept in their own browser until the form is
/// sent. Protected with Data Protection, for one salon, and dead after <see cref="ProvenEmailCookie.Lifetime"/> whatever
/// the browser says: it stands for the code, so it must be as hard to make up.
/// </summary>
public interface IProvenEmailCookie
{
    ProvenEmail? Read(HttpRequest request, Guid tenantId);

    void Write(HttpResponse response, Guid tenantId, ProvenEmail proven);

    void Forget(HttpResponse response);
}

/// <param name="StaySignedIn">The tick beside the code, for the sign-in that follows the booking.</param>
public sealed record ProvenEmail(string Email, bool StaySignedIn)
{
    /// <summary>Keeps the address out of any log line that prints the record.</summary>
    public override string ToString() => nameof(ProvenEmail);
}

public sealed class ProvenEmailCookie(IDataProtectionProvider provider) : IProvenEmailCookie
{
    public const string CookieName = "salon.email";

    /// <summary>Time to fill in a short form, not to come back tomorrow.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private const string Purpose = "Salon.Booking.ProvenEmail.v1";

    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    public ProvenEmail? Read(HttpRequest request, Guid tenantId)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(value));
            return payload is not null && payload.T == tenantId && !string.IsNullOrEmpty(payload.E) ? new ProvenEmail(payload.E, payload.S) : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // Too old, edited, or from before a key rotation: the address is asked for again.
            return null;
        }
    }

    public void Write(HttpResponse response, Guid tenantId, ProvenEmail proven)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(proven);
        var payload = JsonSerializer.Serialize(new Payload(tenantId, proven.Email, proven.StaySignedIn));
        response.Cookies.Append(CookieName, _protector.Protect(payload, Lifetime), Options(response, Lifetime));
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

    private sealed record Payload(Guid T, string E, bool S);
}