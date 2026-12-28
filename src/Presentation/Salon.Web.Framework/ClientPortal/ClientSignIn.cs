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

    /// <summary>True when the text-code sign-in (ADR 0083) is open as well; off by default (ADR 0140).</summary>
    bool ByText { get; }

    /// <summary>True when a booking asks for the email address before anything else (ADR 0153): the flag is on and codes go by email.</summary>
    bool AsksEmailFirst { get; }

    /// <summary>True when clients sign in with an email address and a password (ADR 0159): the flag is on and codes go by email.</summary>
    bool ByPassword { get; }

    /// <summary>True when the pages of <see cref="ByPassword"/> also offer "Continue with Google" (ADR 0163): the flag is on and Google knows us.</summary>
    bool ByGoogle { get; }

    /// <summary>The page a client without a session is sent to: the password, or the page that emails the link (ADR 0113).</summary>
    string PagePath { get; }

    /// <summary>
    /// Where "Sign in" leads from a step of the booking, with the way back to it: the password page (ADR 0159) while
    /// that is open, else the text-code page while that is, else the page that emails the link (ADR 0140). Null while sign-in is not offered.
    /// </summary>
    string? PathFrom(string returnPath);

    /// <summary>The session the request carries for this salon, or null: not offered, no cookie, or one that is not alive.</summary>
    ClientPortalSession? Current(HttpRequest request);

    /// <summary>Starts a session for a client whose number was proven in this very request. Does nothing when not offered.</summary>
    void Start(HttpResponse response, Guid clientId, bool remember);

    /// <summary>Notes that the client is still here.</summary>
    void Slide(HttpResponse response, ClientPortalSession session);

    /// <summary>Removes the cookie from this browser, when the request carried one.</summary>
    void Clear(HttpRequest request, HttpResponse response);
}

public sealed class ClientSignIn(IOptionsMonitor<FeaturesOptions> features, IOptionsMonitor<GoogleOptions> google, ITenantContext tenantContext, IClientPortalSession cookie) : IClientSignIn
{
    public bool IsOffered => features.CurrentValue.ClientPortal && tenantContext.TenantId is not null;

    public bool ByText => IsOffered && features.CurrentValue.TextSignIn;

    public bool AsksEmailFirst => IsOffered && features.CurrentValue is { GetStarted: true, TextCodes: false };

    public bool ByPassword => IsOffered && features.CurrentValue is { ClientPasswords: true, TextCodes: false };

    public bool ByGoogle => ByPassword && GoogleIsOn(features.CurrentValue, google.CurrentValue);

    public string PagePath => ByPassword ? ClientPortalDefaults.PasswordPath : ClientPortalDefaults.LinkPagePath;

    /// <summary>The switches alone, for the one page of the flow that is on no salon's host.</summary>
    internal static bool GoogleIsOn(FeaturesOptions features, GoogleOptions google)
        => features is { ClientPortal: true, ClientPasswords: true, ClientGoogle: true, TextCodes: false } && google.IsComplete;

    public string? PathFrom(string returnPath)
        => IsOffered ? ClientPortalDefaults.WithReturn(ByText && !ByPassword ? ClientPortalDefaults.SignInPath : PagePath, returnPath) : null;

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