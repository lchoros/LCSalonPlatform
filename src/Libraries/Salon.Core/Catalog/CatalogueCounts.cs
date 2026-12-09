namespace Salon.Core.Catalog;

/// <summary>
/// How many entries of a list each filter tile would show (ADR 0114): a top-level category counts its own entries and
/// those of its subcategories, a subcategory its own. Counted once over the entries given (the whole list under the
/// current search and person), so every tile is counted in one pass, whichever tile is chosen. Pure.
/// </summary>
public sealed class CatalogueCounts
{
    private readonly Dictionary<Guid, int> _byCategory;

    private CatalogueCounts(Dictionary<Guid, int> byCategory, int total)
    {
        _byCategory = byCategory;
        Total = total;
    }

    /// <summary>Every entry, the uncategorised ones included: what "All" holds.</summary>
    public int Total { get; }

    /// <summary>The entries filed under <paramref name="categoryId"/> or one of its subcategories; 0 for none.</summary>
    public int For(Guid categoryId) => _byCategory.GetValueOrDefault(categoryId);

    public static CatalogueCounts Count(IEnumerable<CatalogueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var byCategory = new Dictionary<Guid, int>();
        var total = 0;
        foreach (var entry in entries)
        {
            total++;
            if (entry.Category is { } category)
            {
                byCategory[category.Id] = byCategory.GetValueOrDefault(category.Id) + 1;
            }

            if (entry.Parent is { } parent)
            {
                byCategory[parent.Id] = byCategory.GetValueOrDefault(parent.Id) + 1;
            }
        }

        return new CatalogueCounts(byCategory, total);
    }
}