using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// A client's sign-in as the booking flow sees it (ADR 0102): the feature flag, the salon in scope and the client's
/// own cookie in one place, so a slice asks one question. While <see cref="FeaturesOptions.ClientPortal"/> is off
/// nothing is offered, nothing is read and nothing is started. Whether the card behind a session still stands is the
/// service's answer (<c>IClientPortalService.FindClientAsync</c>), not this one's.
/// </summary>
public interface IClientSignIn
{
    /// <summary>True when this salon's clients can sign in: the flag is on and the request is on a salon's host.</summary>
    bool IsOffered { get; }

    /// <summary>The session the request carries for this salon, or null: not offered, no cookie, or one that is not alive.</summary>
    ClientPortalSession? Current(HttpRequest request);

    /// <summary>Starts a session for a client whose number was proven in this very request. Does nothing when not offered.</summary>
    void Start(HttpResponse response, Guid clientId, bool remember);

    /// <summary>Notes that the client is still here.</summary>
    void Slide(HttpResponse response, ClientPortalSession session);

    /// <summary>Removes the cookie from this browser, when the request carried one.</summary>
    void Clear(HttpRequest request, HttpResponse response);
}

public sealed class ClientSignIn(IOptionsMonitor<FeaturesOptions> features, ITenantContext tenantContext, IClientPortalSession cookie) : IClientSignIn
{
    public bool IsOffered => features.CurrentValue.ClientPortal && tenantContext.TenantId is not null;

    public ClientPortalSession? Current(HttpRequest request)
        => IsOffered && tenantContext.TenantId is { } tenantId ? cookie.Read(request, tenantId) : null;

    public void Start(HttpResponse response, Guid clientId, bool remember)
    {
        if (IsOffered && tenantContext.TenantId is { } tenantId)
        {
            cookie.Start(response, tenantId, clientId, remember);
        }
    }

    public void Slide(HttpResponse response, ClientPortalSession session) => cookie.Slide(response, session);

    public void Clear(HttpRequest request, HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Cookies.ContainsKey(ClientPortalDefaults.CookieName))
        {
            cookie.Clear(response);
        }
    }
}
