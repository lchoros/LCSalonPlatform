using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Core.Paging;
using Salon.Data;
using Salon.Services.Catalog;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Catalog.ListServices;

/// <summary>
/// Reads through the tenant filter only. Two queries (services, categories), then filtering, ordering and paging in
/// memory with <see cref="ServiceCatalogue"/>: a salon has tens of services, not thousands. The tiles are the top-level
/// categories; choosing one (or naming one of its subcategories in the address) lists all of it, subcategories too,
/// each named under its parent (ADR 0101).
/// </summary>
public sealed class ListServicesHandler(SalonDbContext db, IServicePhotoService photos) : IRequestHandler<ListServicesQuery, ServiceListPage>
{
    public async Task<ServiceListPage> HandleAsync(ListServicesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var services = await db.Services.AsNoTracking().ToListAsync(cancellationToken);
        var categories = await db.ServiceCategories.AsNoTracking().ToListAsync(cancellationToken);

        var filter = CategoryFilter.For(ServiceGrouping.Group(services, categories), categories, request.CategoryId);
        var inUse = filter.Tops.Select(c => new ServiceCategoryOption(c.Id, c.Name)).ToList();
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : string.Join(' ', ServiceCatalogue.Words(request.Search));
        // Which services have a picture (ADR 0100): the versions in one query, never the bytes.
        var versions = await photos.VersionsAsync(cancellationToken);

        // Variants stay next to each other, in the place of the first of them, exactly as clients see them.
        var rows = ServiceCatalogue.Entries(services, categories, filter.Top?.Id, search)
            .SelectMany(e => e.Services.Select(s => new ServiceListItem(
                s.Id,
                s.Name,
                s.Duration,
                s.BufferAfterMinutes,
                s.ProcessingMinutes,
                new Money(s.Price, s.Currency),
                s.IsActive,
                e.Top?.Name,
                e.Top?.IsActive ?? true,
                s.VariantGroup,
                ServicePhotoAddress.For(s.Id, versions))
            {
                SubcategoryName = e.Parent is null ? null : e.Category!.Name,
                SubcategoryIsActive = e.Category?.IsActive ?? true,
            }))
            .ToList();

        return new ServiceListPage(Pages.Cut(rows, request.Page, ServiceListPage.PageSize), inUse, filter.Top?.Id, search, services.Count);
    }
}