using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Services.Locations;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Components;

/// <summary>
/// The salon's footer on its public pages (ADR 0141), as clients know it from Versum: the pages of the public menu, the
/// client's own way in, the privacy notice, the salon's name and address, the platform's name last. The layout asks
/// for it where the public menu shows and the page is not a booking's focused step; elsewhere the footer stays the one
/// line that keeps the privacy notice one tap away (ADR 0063). A view component, not a slice: it links several slices.
/// </summary>
public sealed class PublicFooterViewComponent(
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ILocationService locations,
    IOptionsMonitor<FeaturesOptions> features) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var cancellationToken = HttpContext.RequestAborted;
        if (tenantContext.TenantId is not { } tenantId || await tenantLookup.FindByIdAsync(tenantId, cancellationToken) is not { } tenant)
        {
            return Content(string.Empty);
        }

        var location = await locations.GetMainAsync(cancellationToken);
        return View(new PublicFooter(
            PublicMenuViewComponent.Items,
            features.CurrentValue.ClientPortal ? ClientPortalDefaults.VisitsPath : null,
            PublicBookingDefaults.PrivacyPath,
            tenant.Name,
            location?.Address));
    }

    /// <summary>Whether a page wears this footer: a salon's public page outside a booking's focused steps.</summary>
    public static bool ShowsOn(PathString path, bool hasTenant, bool focused) => hasTenant && !focused && PublicMenuViewComponent.ShowsOn(path);
}

/// <param name="Pages">The public menu's pages, in its order.</param>
/// <param name="MyBookingsPath">The client's own visits (ADR 0083); null while clients cannot sign in.</param>
/// <param name="Address">The main location on one line; null while the salon has entered none.</param>
public sealed record PublicFooter(IReadOnlyList<PublicMenuItem> Pages, string? MyBookingsPath, string PrivacyPath, string SalonName, string? Address);