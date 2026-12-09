using Microsoft.EntityFrameworkCore;
using Salon.Api.Contracts.Booking;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Catalog;
using Salon.Services.Notifications;
using Salon.Services.Settings;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;

namespace Salon.Web.Features.Api.Booking.ListServices;

/// <summary>
/// GET services of the booking API (ADR 0097): the salon and every active service, in the catalogue's own order, with
/// the price as <c>/book</c> shows it, the parent of a subcategory and the address of a picture (ADR 0119), and the
/// colour of the salon's buttons by name (ADR 0122). No paging
/// and no filter: the app has the whole list and searches on the phone. A query.
/// </summary>
public sealed record BookableServicesQuery : IQuery<ServiceList>;

/// <summary>Reads through the tenant filter only, like the booking page: another salon's services and pictures are not there to find.</summary>
public sealed class BookableServicesHandler(
    SalonDbContext db,
    IServiceOfferingResolver offerings,
    IServicePhotoService photos,
    IPublicUrlBuilder urls,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IVisitBasket basket,
    ISettingService settings) : IRequestHandler<BookableServicesQuery, ServiceList>
{
    public async Task<ServiceList> HandleAsync(BookableServicesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException($"{nameof(BookableServicesQuery)} requires a tenant in scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken) ?? throw new InvalidOperationException($"Tenant {tenantId} is in scope but has no row.");
        var services = await db.Services.AsNoTracking().Where(s => s.IsActive).ToListAsync(cancellationToken);
        var categories = await db.ServiceCategories.AsNoTracking().ToListAsync(cancellationToken);

        // What the people who offer a service charge for it (ADR 0018): one price when they agree, "from" the cheapest when not.
        var spans = await offerings.PriceSpansAsync(services.Select(s => s.Id).ToList(), cancellationToken);

        // Which services have a picture (ADR 0100), as /book asks it: the versions in one query, never the bytes.
        var versions = await photos.VersionsAsync(cancellationToken);

        // The colour of the salon's buttons (ADR 0105, 0122), read as the layout reads it: settings are cached per tenant.
        var look = await settings.LoadAsync<LookSettings>(cancellationToken);
        return ServiceListMapper.Map(tenant, basket.IsOpen, ServiceCatalogue.Entries(services, categories), spans, versions, path => urls.SalonUrl(tenant.Slug, path), look.ButtonColour);
    }
}