using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Salon.Services.ClientPortal;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// The codes a visitor has just entered to make an account or choose a new password (ADR 0159), kept in their own browser
/// until the password is saved. Protected with Data Protection under a purpose of its own, so the cookie of a booking
/// cannot stand in for it, and good for one salon. It carries the ids of the codes and nothing personal: whether they
/// still prove anything is the service's answer, so it works once.
/// </summary>
public interface IClientAccountProofCookie
{
    ClientAccountProof? Read(HttpRequest request, Guid tenantId);

    void Write(HttpResponse response, Guid tenantId, ClientAccountProof proof);

    void Forget(HttpResponse response);
}

public sealed class ClientAccountProofCookie(IDataProtectionProvider provider) : IClientAccountProofCookie
{
    public const string CookieName = "salon.account";

    private const string Purpose = "Salon.ClientPortal.AccountProof.v1";

    private static readonly TimeSpan Lifetime = ClientPasswordRules.ProofLifetime.ToTimeSpan();

    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    public ClientAccountProof? Read(HttpRequest request, Guid tenantId)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(value));
            return payload is not null && payload.T == tenantId ? new ClientAccountProof(payload.E, payload.P, payload.G) : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // Too old, edited, or from before a key rotation: the address is asked for again.
            return null;
        }
    }

    public void Write(HttpResponse response, Guid tenantId, ClientAccountProof proof)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(proof);
        var payload = JsonSerializer.Serialize(new Payload(tenantId, proof.EmailCodeId, proof.TextCodeId, proof.WithoutPassword));
        response.Cookies.Append(CookieName, _protector.Protect(payload, Lifetime), Options(Lifetime));
    }

    public void Forget(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(CookieName, Options(null));
    }

    private static CookieOptions Options(TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Secure = true,
        Path = ClientPortalDefaults.VisitsPath,
        MaxAge = lifetime,
    };

    /// <summary>Tenant, the code that proved the address, the one that proved the number, no password asked (ADR 0163).</summary>
    private sealed record Payload(Guid T, Guid E, Guid? P, bool G = false);
}