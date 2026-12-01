using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Data;

namespace Salon.Web.Features.Catalog.CreateService;

/// <summary>
/// The categories a new service may be filed under, in display order: each active top-level category followed by its
/// active subcategories, labelled "Hair › Women" (ADR 0101). A subcategory of a category switched off is not offered.
/// A query: no transaction, tenant required.
/// </summary>
public sealed record ListCategoryOptionsQuery : IQuery<IReadOnlyList<CategoryOption>>;

/// <summary>Reads through the tenant filter only.</summary>
public sealed class ListCategoryOptionsHandler(SalonDbContext db) : IRequestHandler<ListCategoryOptionsQuery, IReadOnlyList<CategoryOption>>
{
    public async Task<IReadOnlyList<CategoryOption>> HandleAsync(ListCategoryOptionsQuery request, CancellationToken cancellationToken)
        => new CategoryTree(await db.ServiceCategories.AsNoTracking().ToListAsync(cancellationToken)).Options();
}