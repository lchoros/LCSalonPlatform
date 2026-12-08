using Microsoft.EntityFrameworkCore;
using Salon.Core.Catalog;
using Salon.Core.Cqrs;
using Salon.Data;

namespace Salon.Web.Features.Catalog.ManageCategories;

/// <summary>
/// Every top-level category of the current salon (active and inactive) in display order, each with its subcategories
/// in theirs (ADR 0101), and how many services each groups. A query: no transaction, tenant required.
/// </summary>
public sealed record ListCategoriesQuery : IQuery<IReadOnlyList<CategoryListItem>>;

/// <param name="ServiceCount">Services filed directly under this category; a subcategory counts its own.</param>
public sealed record CategoryListItem(Guid Id, string Name, int SortOrder, bool IsActive, int ServiceCount)
{
    /// <summary>The subcategories of a top-level category, in display order; always empty for a subcategory.</summary>
    public IReadOnlyList<CategoryListItem> Subcategories { get; init; } = [];

    /// <summary>The page that files this category's services under its subcategories (ADR 0110); linked only when it has some.</summary>
    public string FileServicesPath => $"/admin/services/categories/{Id}/file";
}

/// <param name="Categories">Top-level categories in display order; empty shows the empty state.</param>
/// <param name="NewName">What the add form posted when it is re-rendered with errors; blank otherwise.</param>
/// <param name="RenamingId">The row whose rename failed validation, so its input keeps the rejected text and shows the messages.</param>
/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
public sealed record ManageCategoriesViewModel(
    IReadOnlyList<CategoryListItem> Categories,
    string NewName,
    Guid? RenamingId,
    string? RenamingName,
    string? Flash)
{
    /// <summary>The category whose "add a subcategory" form failed validation, so its input keeps the text and shows the messages.</summary>
    public Guid? AddingUnderId { get; init; }

    /// <summary>What that form posted.</summary>
    public string? SubcategoryName { get; init; }
}

/// <summary>Reads through the tenant filter only; one query for the categories and one grouped count for the services.</summary>
public sealed class ListCategoriesHandler(SalonDbContext db) : IRequestHandler<ListCategoriesQuery, IReadOnlyList<CategoryListItem>>
{
    public async Task<IReadOnlyList<CategoryListItem>> HandleAsync(ListCategoriesQuery request, CancellationToken cancellationToken)
    {
        var categories = await db.ServiceCategories.AsNoTracking().ToListAsync(cancellationToken);

        var counts = await db.Services
            .AsNoTracking()
            .Where(s => s.CategoryId != null)
            .GroupBy(s => s.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.CategoryId, g => g.Count, cancellationToken);

        var tree = new CategoryTree(categories);
        CategoryListItem Item(ServiceCategory c) => new(c.Id, c.Name, c.SortOrder, c.IsActive, counts.GetValueOrDefault(c.Id));
        return tree.Tops
            .Select(top => Item(top) with { Subcategories = [.. tree.ChildrenOf(top.Id).Select(Item)] })
            .ToList();
    }
}