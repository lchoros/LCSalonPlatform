using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Services.Catalog;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Catalog.ShowServicePhoto;

/// <summary>
/// <c>GET /service-photo/{serviceId}?v={version}</c> on the salon's host (ADR 0100): a service's picture, for the
/// public list of services and the admin pages. Without a sign-in, because clients choose a service before they are
/// anybody to us — so a visitor is given the picture of a service the salon offers now and no other; a signed-in user
/// of the salon also sees the pictures of services switched off (the admin list shows them). Another salon's id finds
/// nothing (the tenant filter). The bytes came from a user: they go out as the kind of picture their first bytes were
/// found to be, with sniffing switched off and a policy that lets the response do nothing but be an image — the same
/// answer as a staff photo (ADR 0088).
/// </summary>
[RequireTenant]
public sealed class ShowServicePhotoController(IDispatcher dispatcher, ITenantContext tenantContext) : SalonControllerBase
{
    /// <summary>
    /// Opened on its own the response may load nothing and run nothing; the style allowance is for the page a browser
    /// builds around a bare image, which styles itself.
    /// </summary>
    private const string OnlyAnImage = "default-src 'none'; style-src 'unsafe-inline'; sandbox";

    [HttpGet(ServicePhotoAddress.Route)]
    public async Task<IActionResult> Show(Guid serviceId, [FromQuery(Name = ServicePhotoAddress.VersionParameter)] string? version, CancellationToken cancellationToken)
    {
        var photo = await dispatcher.SendAsync(new ServicePhotoQuery(serviceId), cancellationToken);
        var signedIn = IsSignedInHere();
        if (photo is null || (!photo.ServiceIsActive && !signedIn))
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = OnlyAnImage;
        Response.Headers.CacheControl = ServicePhotoAddress.CacheControlFor(
            photo.ServiceIsActive,
            string.Equals(version, photo.Version, StringComparison.Ordinal),
            User.Identity?.IsAuthenticated == true);
        return File(photo.Content.ToArray(), photo.ContentType, lastModified: null, entityTag: new EntityTagHeaderValue($"\"{photo.Version}\""));
    }

    /// <summary>A cookie of another salon does not count on this salon's host (the same test the permission filter makes).</summary>
    private bool IsSignedInHere()
        => User.Identity?.IsAuthenticated == true
            && Guid.TryParse(User.FindFirst(UserClaimTypes.TenantId)?.Value, out var claimedTenant)
            && claimedTenant == tenantContext.TenantId;
}

/// <summary>The service's picture with whether the service is active; null when this salon has none for that id. A query: tenant required.</summary>
public sealed record ServicePhotoQuery(Guid ServiceId) : IQuery<ServicePhotoFile?>;

public sealed class ServicePhotoHandler(IServicePhotoService photos) : IRequestHandler<ServicePhotoQuery, ServicePhotoFile?>
{
    public Task<ServicePhotoFile?> HandleAsync(ServicePhotoQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.FindAsync(request.ServiceId, cancellationToken);
    }
}