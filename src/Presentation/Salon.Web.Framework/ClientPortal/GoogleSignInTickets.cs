using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using NodaTime;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// The two halves of one trip to Google (ADR 0163). The state travels with the browser through Google and says which
/// salon to come back to; the cookie stays on that salon's host. Only the browser that holds both may finish, so nobody
/// can be signed in to somebody else's account by a link they were sent.
/// </summary>
public interface IGoogleSignInTickets
{
    /// <summary>Starts a trip: writes the cookie and answers with what Google is asked.</summary>
    GoogleSignInRequest Begin(HttpResponse response, Guid tenantId, string? returnPath, bool staySignedIn);

    /// <summary>The state Google handed back, also when it is too old to finish with; null when we did not make it.</summary>
    GoogleSignInState? Read(string? state);

    /// <summary>
    /// The other half, once: the cookie is removed whatever the answer. Null when the state is not this salon's or too
    /// old, or when the cookie is missing or belongs to another trip.
    /// </summary>
    GoogleSignInTrip? Take(HttpRequest request, HttpResponse response, Guid tenantId, GoogleSignInState? state);
}

/// <param name="ReturnPath">A step of the booking to go back to; null for "My bookings".</param>
public sealed record GoogleSignInState(Guid TenantId, string Nonce, string? ReturnPath, Instant ExpiresAt);

public sealed record GoogleSignInTrip(string Nonce, string CodeVerifier, bool StaySignedIn)
{
    /// <summary>Keeps both secrets out of any log line that prints the record.</summary>
    public override string ToString() => nameof(GoogleSignInTrip);
}

public sealed class GoogleSignInTickets(IDataProtectionProvider provider, IClock clock) : IGoogleSignInTickets
{
    public const string CookieName = "salon.google";

    /// <summary>Time to pick an account and type its password.</summary>
    public static readonly Duration Lifetime = Duration.FromMinutes(10);

    private const int SecretBytes = 32;

    private readonly IDataProtector _states = provider.CreateProtector("Salon.ClientPortal.GoogleState.v1");
    private readonly IDataProtector _cookies = provider.CreateProtector("Salon.ClientPortal.GoogleTrip.v1");

    public GoogleSignInRequest Begin(HttpResponse response, Guid tenantId, string? returnPath, bool staySignedIn)
    {
        ArgumentNullException.ThrowIfNull(response);
        var nonce = Secret();
        var verifier = Secret();
        var state = new StatePayload(tenantId, nonce, ClientPortalDefaults.SafeReturn(returnPath), (clock.GetCurrentInstant() + Lifetime).ToUnixTimeTicks());
        response.Cookies.Append(CookieName, Seal(_cookies, new TripPayload(tenantId, nonce, verifier, staySignedIn)), Options(Lifetime.ToTimeSpan()));
        return new GoogleSignInRequest(Seal(_states, state), nonce, WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public GoogleSignInState? Read(string? state)
        => Open<StatePayload>(_states, state) is { N: not null } payload
            ? new GoogleSignInState(payload.T, payload.N, ClientPortalDefaults.SafeReturn(payload.R), Instant.FromUnixTimeTicks(payload.X))
            : null;

    public GoogleSignInTrip? Take(HttpRequest request, HttpResponse response, Guid tenantId, GoogleSignInState? state)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(response);
        var trip = Open<TripPayload>(_cookies, request.Cookies[CookieName]);
        response.Cookies.Delete(CookieName, Options(null));
        return state is not null && state.TenantId == tenantId && clock.GetCurrentInstant() < state.ExpiresAt
            && trip is { N: not null, V: not null } && trip.T == tenantId
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(trip.N), Encoding.UTF8.GetBytes(state.Nonce))
            ? new GoogleSignInTrip(trip.N, trip.V, trip.S)
            : null;
    }

    private static string Secret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(SecretBytes));

    private static string Seal<T>(IDataProtector protector, T payload) => protector.Protect(JsonSerializer.Serialize(payload));

    private static T? Open<T>(IDataProtector protector, string? value)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(protector.Unprotect(value));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            // Made up, edited, or from before a key rotation.
            return null;
        }
    }

    /// <summary>Lax: the browser comes back from Google by following a link, and must bring the cookie along.</summary>
    private static CookieOptions Options(TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Secure = true,
        Path = ClientPortalDefaults.GooglePath,
        MaxAge = lifetime,
    };

    /// <summary>Tenant, nonce, the way back, the end of its life (Unix ticks). Short names keep the address short.</summary>
    private sealed record StatePayload(Guid T, string? N, string? R, long X);

    /// <summary>Tenant, nonce, PKCE verifier, "keep me signed in".</summary>
    private sealed record TripPayload(Guid T, string? N, string? V, bool S);
}