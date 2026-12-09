using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Salon.Core.Cqrs;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Booking.ShowSalonPhoto;

/// <summary>
/// <c>GET /salon-photo/{photoId}?v={version}</c> on the salon's host (ADR 0117): a photo of the salon, for its "About
/// us" page and the owner's form. Without a sign-in, because the page is for anybody. Another salon's id finds nothing
/// (the tenant filter). The bytes came from a user: they go out as the kind of picture their first bytes were found to
/// be, with sniffing switched off and a policy that lets the response do nothing but be an image — the same answer as a
/// staff photo and a service picture (ADR 0088, ADR 0100).
/// </summary>
[RequireTenant]
public sealed class ShowSalonPhotoController(IDispatcher dispatcher) : SalonControllerBase
{
    /// <summary>
    /// Opened on its own the response may load nothing and run nothing; the style allowance is for the page a browser
    /// builds around a bare image, which styles itself.
    /// </summary>
    private const string OnlyAnImage = "default-src 'none'; style-src 'unsafe-inline'; sandbox";

    [HttpGet(SalonPhotoAddress.Route)]
    public async Task<IActionResult> Show(Guid photoId, [FromQuery(Name = SalonPhotoAddress.VersionParameter)] string? version, CancellationToken cancellationToken)
    {
        var photo = await dispatcher.SendAsync(new SalonPhotoQuery(photoId), cancellationToken);
        if (photo is null)
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = OnlyAnImage;
        Response.Headers.CacheControl = SalonPhotoAddress.CacheControlFor(
            string.Equals(version, photo.Version, StringComparison.Ordinal),
            User.Identity?.IsAuthenticated == true);
        return File(photo.Content.ToArray(), photo.ContentType, lastModified: null, entityTag: new EntityTagHeaderValue($"\"{photo.Version}\""));
    }
}

/// <summary>The photo; null when this salon has none with that id. A query: tenant required.</summary>
public sealed record SalonPhotoQuery(Guid PhotoId) : IQuery<SalonPhotoFile?>;

public sealed class SalonPhotoHandler(ISalonPhotoService photos) : IRequestHandler<SalonPhotoQuery, SalonPhotoFile?>
{
    public Task<SalonPhotoFile?> HandleAsync(SalonPhotoQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.FindAsync(request.PhotoId, cancellationToken);
    }
}
