using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Data;

namespace Salon.Web.Features.Catalog.FileServices;

/// <summary>
/// The filing page of one top-level category (ADR 0110): every service of the category and of its subcategories, in
/// use or not, in the list's order, each with where it sits and where the page proposes to put it. Null when the
/// salon has no such top-level category with at least one subcategory (another salon's, a subcategory, a category
/// without subcategories or an unknown id): there is nothing to file into. A query: no transaction, tenant required.
/// </summary>
public sealed record FileServicesQuery(Guid CategoryId) : IQuery<FileServicesPage?>;

/// <param name="Category">The top-level category's name.</param>
/// <param name="Places">Where a service may go: the category itself first, then its subcategories in their order.</param>
/// <param name="Rows">The services of the family in the list's order; empty when it has none.</param>
public sealed record FileServicesPage(Guid CategoryId, string Category, IReadOnlyList<FilingPlace> Places, IReadOnlyList<FilingRow> Rows);

/// <summary>One choice of a row's picker.</summary>
/// <param name="IsActive">False for a subcategory (or a category) that is switched off: still offered, marked as off.</param>
public sealed record FilingPlace(Guid Id, string Name, bool IsActive);

/// <param name="SitsIn">The category the service is filed under now.</param>
/// <param name="Chosen">What the picker shows: the suggestion when there is one, else <paramref name="SitsIn"/>.</param>
/// <param name="IsSuggested">True when <paramref name="Chosen"/> comes from the name (<see cref="ServiceFiling"/>), so Save would move it.</param>
public sealed record FilingRow(Guid ServiceId, string Name, bool IsActive, Guid SitsIn, Guid Chosen, bool IsSuggested);

/// <summary>Reads through the tenant filter only: one query for the categories, one for the family's services.</summary>
public sealed class FileServicesQueryHandler(SalonDbContext db) : IRequestHandler<FileServicesQuery, FileServicesPage?>
{
    public async Task<FileServicesPage?> HandleAsync(FileServicesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var categories = await db.ServiceCategories.AsNoTracking().ToListAsync(cancellationToken);
        var tree = new CategoryTree(categories);
        var top = tree.Find(request.CategoryId);
        if (!CategoryTree.CanHoldSubcategories(top) || tree.ChildrenOf(top!.Id) is not { Count: > 0 } subcategories)
        {
            return null;
        }

        List<Guid> family = [top.Id, .. subcategories.Select(c => c.Id)];
        var services = await db.Services.AsNoTracking().Where(s => s.CategoryId != null && family.Contains(s.CategoryId.Value)).ToListAsync(cancellationToken);

        var rows = ServiceGrouping.Group(services, categories)
            .SelectMany(g => g.Services)
            .Select(s =>
            {
                var sitsIn = s.CategoryId!.Value;
                var suggested = ServiceFiling.Suggest(s.Name, sitsIn, top.Id, subcategories);
                return new FilingRow(s.Id, s.Name, s.IsActive, sitsIn, suggested?.Id ?? sitsIn, suggested is not null);
            })
            .ToList();

        var places = subcategories.Prepend(top).Select(c => new FilingPlace(c.Id, c.Name, c.IsActive)).ToList();
        return new FileServicesPage(top.Id, top.Name, places, rows);
    }
}