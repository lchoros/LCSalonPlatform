namespace Salon.Core.Catalog;

/// <summary>
/// What a service list offers to filter by and what is chosen (ADR 0101). The first row is the top-level categories
/// in use; once one is chosen, a second row offers its subcategories that are shown (on, under a parent that is on)
/// and hold at least one of the services listed. An address may name a subcategory: that chooses its parent in the
/// first row and itself in the second. An id the salon does not have, or a subcategory the second row does not
/// offer, chooses its parent or nothing; no address is an error. Pure.
/// </summary>
/// <param name="Tops">Top-level categories that hold a service, directly or through a subcategory, in display order.</param>
/// <param name="Top">The chosen top-level category; null for "all".</param>
/// <param name="Subcategories">The second row: empty unless <paramref name="Top"/> has subcategories to offer.</param>
/// <param name="Subcategory">The chosen subcategory; null for all of <paramref name="Top"/>.</param>
public sealed record CategoryFilter(IReadOnlyList<ServiceCategory> Tops, ServiceCategory? Top, IReadOnlyList<ServiceCategory> Subcategories, ServiceCategory? Subcategory)
{
    /// <summary>The id the list is narrowed to: the subcategory, else the top-level category (with its subcategories), else none.</summary>
    public Guid? NarrowTo => (Subcategory ?? Top)?.Id;

    /// <param name="groups">The groups of the services listed, from <see cref="ServiceGrouping.Group"/>.</param>
    /// <param name="categories">Every category of the salon, so a parent switched off is known.</param>
    /// <param name="wanted">The id the address asked for, if any.</param>
    public static CategoryFilter For(IReadOnlyList<ServiceGroup> groups, IEnumerable<ServiceCategory> categories, Guid? wanted)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(categories);

        var tree = new CategoryTree(categories);
        var tops = groups.Where(g => g.Top is not null).Select(g => g.Top!).DistinctBy(c => c.Id).ToList();
        var asked = wanted is { } id ? tree.Find(id) : null;
        var top = asked is null ? null : tops.FirstOrDefault(c => c.Id == tree.TopOf(asked).Id);
        if (top is null)
        {
            return new CategoryFilter(tops, null, [], null);
        }

        var subcategories = groups
            .Where(g => g.Parent?.Id == top.Id && tree.IsShown(g.Category!))
            .Select(g => g.Category!)
            .ToList();
        return new CategoryFilter(tops, top, subcategories, subcategories.FirstOrDefault(c => c.Id == asked!.Id));
    }
}