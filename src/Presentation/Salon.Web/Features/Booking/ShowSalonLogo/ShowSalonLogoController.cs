using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Salon.Core.Cqrs;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Booking.ShowSalonLogo;

/// <summary>
/// <c>GET /salon-logo/{logoId}?v={version}</c> on the salon's host (ADR 0132): the salon's own logo, for the header of
/// its public pages and the owner's form. Without a sign-in, because the pages are for anybody. Another salon's id finds
/// nothing (the tenant filter), on any host. The bytes came from a user: they go out as the kind of picture their first
/// bytes were found to be, with sniffing switched off and a policy that lets the response do nothing but be an image —
/// the same answer as the salon's photos (ADR 0117).
/// </summary>
[RequireTenant]
public sealed class ShowSalonLogoController(IDispatcher dispatcher) : SalonControllerBase
{
    /// <summary>
    /// Opened on its own the response may load nothing and run nothing; the style allowance is for the page a browser
    /// builds around a bare image, which styles itself.
    /// </summary>
    private const string OnlyAnImage = "default-src 'none'; style-src 'unsafe-inline'; sandbox";

    [HttpGet(SalonLogoAddress.Route)]
    public async Task<IActionResult> Show(Guid logoId, [FromQuery(Name = SalonLogoAddress.VersionParameter)] string? version, CancellationToken cancellationToken)
    {
        var logo = await dispatcher.SendAsync(new SalonLogoQuery(logoId), cancellationToken);
        if (logo is null)
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = OnlyAnImage;
        Response.Headers.CacheControl = SalonLogoAddress.CacheControlFor(
            string.Equals(version, logo.Version, StringComparison.Ordinal),
            User.Identity?.IsAuthenticated == true);
        return File(logo.Content.ToArray(), logo.ContentType, lastModified: null, entityTag: new EntityTagHeaderValue($"\"{logo.Version}\""));
    }
}

/// <summary>The logo; null when this salon has none with that id. A query: tenant required.</summary>
public sealed record SalonLogoQuery(Guid LogoId) : IQuery<SalonLogoFile?>;

public sealed class SalonLogoHandler(ISalonLogoService logos) : IRequestHandler<SalonLogoQuery, SalonLogoFile?>
{
    public Task<SalonLogoFile?> HandleAsync(SalonLogoQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return logos.FindAsync(request.LogoId, cancellationToken);
    }
}