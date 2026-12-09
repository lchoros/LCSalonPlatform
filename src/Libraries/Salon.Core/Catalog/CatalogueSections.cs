namespace Salon.Core.Catalog;

/// <summary>A run of entries under one heading; a null <see cref="Subcategory"/> has no heading.</summary>
public sealed record CatalogueSection(ServiceCategory? Subcategory, IReadOnlyList<CatalogueEntry> Entries);

/// <summary>
/// How a list of entries is cut under headings (ADR 0114). The whole list, a subcategory and "Popular" are one run
/// without a heading, as the owner asked on 2026-11-25 (the tiles name the categories). A chosen category with
/// subcategories is split: the entries filed directly under it first, without a heading, then one section per
/// subcategory in the order the entries come (the catalogue's); a subcategory with no entry has no section. Pure.
/// </summary>
public static class CatalogueSections
{
    public static IReadOnlyList<CatalogueSection> Whole(IReadOnlyList<CatalogueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Count == 0 ? [] : [new CatalogueSection(null, entries)];
    }

    public static IReadOnlyList<CatalogueSection> BySubcategory(IReadOnlyList<CatalogueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var sections = new List<CatalogueSection>();
        var own = entries.Where(e => e.Parent is null).ToList();
        if (own.Count > 0)
        {
            sections.Add(new CatalogueSection(null, own));
        }

        sections.AddRange(entries
            .Where(e => e.Parent is not null)
            .GroupBy(e => e.Category!.Id)
            .Select(g => new CatalogueSection(g.First().Category, [.. g])));
        return sections;
    }
}