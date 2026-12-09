using Salon.Mobile.Core.Mvvm;

namespace Salon.Mobile.Core.Screens.Services;

/// <summary>One bookable service as a line of the list, or as one option under a group's row.</summary>
/// <param name="Label">The option's own label under a group; the service's name otherwise.</param>
/// <param name="PriceText">"£45.00" or "from £16.00".</param>
/// <param name="DurationText">"45 min".</param>
public sealed record ServiceOption(Guid ServiceId, string Name, string Label, string? Description, string PriceText, string DurationText, bool IsPopular);

/// <summary>
/// A row of the service list: a single service (<see cref="OnlyOption"/> set), or the options of one service under one row
/// that opens (<see cref="IsGroup"/>, <see cref="Options"/>). A tap on the row is <c>ServicesScreen.TapRowCommand</c>.
/// </summary>
public sealed class ServiceRow : ObservableObject
{
    private bool _isExpanded;

    internal ServiceRow(string key, string name, string? description, string priceText, string durationText, IReadOnlyList<ServiceOption> options, string? optionsSummary, bool isExpanded)
    {
        Key = key;
        Name = name;
        Description = description;
        PriceText = priceText;
        DurationText = durationText;
        Options = options;
        OptionsSummary = optionsSummary;
        Letter = LetterOf(name);
        _isExpanded = isExpanded;
    }

    /// <summary>Stable across filtering: the service id, or "group:" and the group's name.</summary>
    public string Key { get; }

    public string Name { get; }

    /// <summary>What the salon wrote about a single service; always null on a group's row, as on the web (ADR 0118).</summary>
    public string? Description { get; }

    /// <summary>
    /// The service's price; for a group the range from its cheapest to its dearest ("£9.00 – £14.00"), or one price
    /// when they are all the same, as on the web (ADR 0119). From a server that does not say the dearest price of an
    /// option people charge differently for, "from" the cheapest.
    /// </summary>
    public string PriceText { get; }

    /// <summary>"45 min"; for a group the range, "30–60 min".</summary>
    public string DurationText { get; }

    /// <summary>The options under a group's row; the one service for a single row.</summary>
    public IReadOnlyList<ServiceOption> Options { get; }

    public bool IsGroup => Options.Count > 1;

    /// <summary>The service a single row books; null for a group.</summary>
    public ServiceOption? OnlyOption => IsGroup ? null : Options[0];

    /// <summary>"Options: 2" under a closed group's row, the web's words; null for a single row.</summary>
    public string? OptionsSummary { get; }

    /// <summary>
    /// The service's picture on the salon's host (ADR 0100); for a group the picture of its first option that has one.
    /// Null where there is none, or from a server that sends none: <see cref="Letter"/> is shown.
    /// </summary>
    public Uri? PhotoUrl { get; internal init; }

    /// <summary>The letter in the circle where there is no picture, and while one loads or when it fails.</summary>
    public string Letter { get; }

    /// <summary>
    /// The subcategory heading above this row when a category with subcategories is chosen and none of them is
    /// (ADR 0114): set on the first row of each subcategory; null otherwise.
    /// </summary>
    public string? Heading { get; internal init; }

    public bool IsExpanded
    {
        get => _isExpanded;
        internal set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>
    /// The web's rule for the letter (Monogram, ADR 0080): the first letter of the title after any code before a colon
    /// ("HAIR KIDS 21: Boy's Haircut" is "B"), as a capital; a dot for a title with none.
    /// </summary>
    public static string LetterOf(string? title)
    {
        var text = title ?? string.Empty;
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0 && colon + 1 < text.Length)
        {
            text = text[(colon + 1)..];
        }

        text = text.TrimStart();
        return text.Length == 0 ? "·" : char.ToUpperInvariant(text[0]).ToString();
    }
}

/// <summary>
/// A filter chip over the list. The first row: All, Popular, or a top-level category. The second row, under a chosen
/// category with subcategories (ADR 0101): "All Hair", then each subcategory. Every chip counts the rows it would show
/// under the current search (ADR 0114); one that would show none stays, pale.
/// </summary>
public sealed class FilterChip : ObservableObject
{
    public const string AllKey = "all";
    public const string PopularKey = "popular";
    public const string CategoryPrefix = "category:";
    public const string AllInPrefix = "all-in:";
    public const string SubcategoryPrefix = "subcategory:";

    private bool _isSelected;
    private int _count;
    private string _description;

    internal FilterChip(string key, string label, string? category, bool isSelected, string? subcategory = null, bool isSecondRow = false)
    {
        Key = key;
        Label = label;
        Category = category;
        Subcategory = subcategory;
        IsSecondRow = isSecondRow;
        _isSelected = isSelected;
        _description = label;
    }

    public string Key { get; }

    public string Label { get; }

    /// <summary>The top-level category's name on a category chip and on every chip of the second row; null for All and Popular.</summary>
    public string? Category { get; }

    /// <summary>The subcategory's name on a subcategory chip; null on every other, "All Hair" included.</summary>
    public string? Subcategory { get; }

    /// <summary>A chip of the second row, under the chosen category.</summary>
    public bool IsSecondRow { get; }

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>How many rows the chip would show under the current search; a service with options counts once.</summary>
    public int Count
    {
        get => _count;
        private set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(IsPale));
            }
        }
    }

    /// <summary>Nothing under the current search: drawn pale and still tappable, so the row does not jump while the client types.</summary>
    public bool IsPale => _count == 0;

    /// <summary>What a screen reader says: the label and the count in words ("Hair, 12 services").</summary>
    public string Description
    {
        get => _description;
        private set => SetProperty(ref _description, value);
    }

    internal void SetCount(int count, string description)
    {
        Count = count;
        Description = description;
    }
}