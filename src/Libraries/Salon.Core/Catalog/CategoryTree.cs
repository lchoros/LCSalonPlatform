namespace Salon.Core.Catalog;

/// <summary>
/// A salon's categories as the two-level tree they form (ADR 0101): top-level categories ("Hair") and the
/// subcategories under them ("Women", "Men"). Pure; the lists, the pickers, the import and the export read the same
/// order and the same rules from here. Order: top-level categories by sort order then name, each followed by its own
/// subcategories by sort order then name. A subcategory whose parent is not among the categories given stands as a
/// top-level one, so nothing ever disappears from a list.
/// </summary>
public sealed class CategoryTree
{
    /// <summary>Joins a parent and a subcategory where both are named in one line of a picker: "Hair › Women".</summary>
    public const string LabelSeparator = " › ";

    private readonly Dictionary<Guid, ServiceCategory> _byId;
    private readonly ILookup<Guid, ServiceCategory> _children;

    public CategoryTree(IEnumerable<ServiceCategory> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);

        _byId = categories.ToDictionary(c => c.Id);
        Tops = Sorted(_byId.Values.Where(IsTopLevel));
        _children = Sorted(_byId.Values.Where(c => !IsTopLevel(c))).ToLookup(c => c.ParentId!.Value);
        Ordered = [.. Tops.SelectMany(top => _children[top.Id].Prepend(top))];
    }

    /// <summary>Top-level categories in display order.</summary>
    public IReadOnlyList<ServiceCategory> Tops { get; }

    /// <summary>Every category in display order: each top-level one followed by its subcategories.</summary>
    public IReadOnlyList<ServiceCategory> Ordered { get; }

    /// <summary>
    /// The rule of two levels: only a top-level category may hold subcategories, so a subcategory never gets children.
    /// </summary>
    public static bool CanHoldSubcategories(ServiceCategory? parent) => parent is { ParentId: null };

    /// <summary>The category with this id, or null when it is not among the categories given.</summary>
    public ServiceCategory? Find(Guid id) => _byId.GetValueOrDefault(id);

    /// <summary>The subcategories of a top-level category in display order; empty for any other id.</summary>
    public IReadOnlyList<ServiceCategory> ChildrenOf(Guid id) => [.. _children[id]];

    /// <summary>The parent of a subcategory; null for a top-level category or one that stands as one.</summary>
    public ServiceCategory? ParentOf(ServiceCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        return IsTopLevel(category) ? null : _byId[category.ParentId!.Value];
    }

    /// <summary>The top-level category a category belongs to: its parent, or itself when it is top-level.</summary>
    public ServiceCategory TopOf(ServiceCategory category) => ParentOf(category) ?? category;

    /// <summary>True when <paramref name="categoryId"/> is <paramref name="wanted"/> or one of its subcategories.</summary>
    public bool IsWithin(Guid? categoryId, Guid wanted)
        => categoryId is { } id && (id == wanted || (Find(id) is { } category && ParentOf(category)?.Id == wanted));

    /// <summary>A category clients and pickers see: it is on, and so is its parent. Switching a parent off hides its subcategories too.</summary>
    public bool IsShown(ServiceCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        return category.IsActive && (ParentOf(category)?.IsActive ?? true);
    }

    /// <summary>How a picker names a category on one line: "Hair" or "Hair › Women".</summary>
    public string Label(ServiceCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        return ParentOf(category) is { } parent ? parent.Name + LabelSeparator + category.Name : category.Name;
    }

    /// <summary>
    /// What a service form offers, in display order and labelled for one line: the categories that are shown, plus
    /// <paramref name="keep"/> (the service's own category) when it is not, so the form never loses it.
    /// </summary>
    public IReadOnlyList<CategoryOption> Options(Guid? keep = null)
        => [.. Ordered.Where(c => IsShown(c) || c.Id == keep).Select(c => new CategoryOption(c.Id, Label(c), ParentOf(c) is not null))];

    /// <summary>
    /// Top-level when it has no parent among the categories given, or when that parent has one itself: a third level
    /// (or a loop) is refused by the rules and, should the data hold one anyway, stands at the top rather than vanish.
    /// </summary>
    private bool IsTopLevel(ServiceCategory category)
        => category.ParentId is not { } parentId
           || !_byId.TryGetValue(parentId, out var parent)
           || (parent.ParentId is { } grandparentId && _byId.ContainsKey(grandparentId));

    private static List<ServiceCategory> Sorted(IEnumerable<ServiceCategory> categories)
        => [.. categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)];
}

/// <summary>One choice of a category picker.</summary>
/// <param name="Label">The category's name, or "Parent › Subcategory" for a subcategory.</param>
public sealed record CategoryOption(Guid Id, string Label, bool IsSubcategory);