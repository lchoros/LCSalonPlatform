using System.Globalization;
using System.Text;
using System.Windows.Input;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Booking;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Mvvm;
using Salon.Mobile.Core.Navigation;

namespace Salon.Mobile.Core.Screens.Services;

/// <summary>
/// The service list (BOOKING-API step 1): loaded once, then filtered and searched on the phone. Options of one service
/// share a row that opens. The chips are the web's tiles (ADR 0101, 0114, 0119): the top-level categories, a second
/// row of subcategories under a chosen category that has them, headings when none of those is chosen, and on every
/// chip the count of rows it holds under the search. In adding mode (<see cref="BookingSession.IsAdding"/>) the
/// services already in the visit are not offered and a choice extends the visit; otherwise a choice starts a new one.
/// Either way the staff step follows (ADR 0104), which goes on to the time screen.
/// </summary>
public sealed class ServicesScreen : ObservableObject
{
    private readonly IBookingApi _api;
    private readonly INavigator _navigator;
    private readonly BookingSession _session;
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);

    private bool _isBusy;
    private string? _errorMessage;
    private string? _message;
    private string _searchText = string.Empty;
    private string _selectedChipKey = FilterChip.AllKey;
    private string? _selectedSubcategory;
    private bool _isAdding;
    private IReadOnlyList<FilterChip> _chips = [];
    private IReadOnlyList<FilterChip> _subchips = [];
    private IReadOnlyList<ServiceRow> _rows = [];

    public ServicesScreen(IBookingApi api, INavigator navigator, BookingSession session, IAppText text)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(text);
        _api = api;
        _navigator = navigator;
        _session = session;
        Text = text;

        LoadCommand = new AsyncCommand(LoadAsync);
        RetryCommand = new AsyncCommand(RetryAsync);
        SelectChipCommand = new RelayCommand<FilterChip>(SelectChip);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        TapRowCommand = new AsyncCommand<ServiceRow>(TapRowAsync);
        ChooseServiceCommand = new AsyncCommand<ServiceOption>(ChooseServiceAsync);
        BackToBookingCommand = new AsyncCommand(BackToBookingAsync);
        DismissMessageCommand = new RelayCommand(() => Message = null);
    }

    /// <summary>The app's words: bind labels as <c>Text[key]</c> (<see cref="TextKeys"/>).</summary>
    public IAppText Text { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>Why the list could not be loaded (offline, refused); with <see cref="RetryCommand"/>.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => _errorMessage is not null;

    /// <summary>A passing message over the list (the visit is full).</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string SalonName => _session.Salon?.Name ?? string.Empty;

    public bool IsAdding
    {
        get => _isAdding;
        private set
        {
            if (SetProperty(ref _isAdding, value))
            {
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Lead));
            }
        }
    }

    /// <summary>"Choose a service", or "Add another service" in adding mode.</summary>
    public string Title => Text[_isAdding ? TextKeys.ServicesAddTitle : TextKeys.ServicesTitle];

    /// <summary>The line under the title in adding mode; null otherwise.</summary>
    public string? Lead => _isAdding ? Text[TextKeys.ServicesAddLead] : null;

    /// <summary>The search box; every change filters the list at once.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                Rebuild();
            }
        }
    }

    /// <summary>
    /// All, then Popular when any service is ticked for it, then each top-level category in the salon's order (the
    /// order in which they first come in the list). From a server that names no parents, every category is top-level.
    /// </summary>
    public IReadOnlyList<FilterChip> Chips
    {
        get => _chips;
        private set => SetProperty(ref _chips, value);
    }

    /// <summary>
    /// The second row under a chosen category with subcategories: "All Hair", then each subcategory in the salon's
    /// order. Empty otherwise.
    /// </summary>
    public IReadOnlyList<FilterChip> Subchips
    {
        get => _subchips;
        private set
        {
            if (SetProperty(ref _subchips, value))
            {
                OnPropertyChanged(nameof(HasSubchips));
                OnPropertyChanged(nameof(SubchipsDescription));
            }
        }
    }

    public bool HasSubchips => _subchips.Count > 0;

    /// <summary>What a screen reader calls the second row: "Subcategories of Hair".</summary>
    public string? SubchipsDescription => _subchips.Count > 0 ? Text.Format(TextKeys.ServicesSubcategories, _subchips[0].Category) : null;

    public IReadOnlyList<ServiceRow> Rows
    {
        get => _rows;
        private set
        {
            if (SetProperty(ref _rows, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(HasNoMatch));
            }
        }
    }

    /// <summary>The salon offers nothing to book (online): show <see cref="TextKeys.ServicesNone"/>.</summary>
    public bool IsEmpty => _session.HasServices && OfferedServices().Count == 0;

    /// <summary>There are services, but none passes the search and the chip: show <see cref="TextKeys.ServicesNoMatch"/> and "Show all".</summary>
    public bool HasNoMatch => _rows.Count == 0 && _session.HasServices && !IsEmpty;

    public ICommand LoadCommand { get; }

    public ICommand RetryCommand { get; }

    /// <summary>Parameter: a <see cref="FilterChip"/>.</summary>
    public ICommand SelectChipCommand { get; }

    /// <summary>Back to All with an empty search.</summary>
    public ICommand ClearFiltersCommand { get; }

    /// <summary>Parameter: a <see cref="ServiceRow"/>. A group opens or closes; a single service is chosen.</summary>
    public ICommand TapRowCommand { get; }

    /// <summary>Parameter: a <see cref="ServiceOption"/>, a row's <see cref="ServiceRow.OnlyOption"/> or one of a group's options.</summary>
    public ICommand ChooseServiceCommand { get; }

    /// <summary>In adding mode: back to the time screen with the visit as it was.</summary>
    public ICommand BackToBookingCommand { get; }

    public ICommand DismissMessageCommand { get; }

    /// <summary>Call when the screen appears. Loads the list the first time only; the mode is read again every time.</summary>
    public async Task LoadAsync()
    {
        IsAdding = _session.IsAdding && _session.Parts.Count > 0;
        Message = null;

        if (!_session.HasServices)
        {
            IsBusy = true;
            ErrorMessage = null;
            var result = await _api.GetServicesAsync().ConfigureAwait(true);
            IsBusy = false;

            if (!result.IsOk)
            {
                ErrorMessage = ScreenText.Failure(Text, result);
                return;
            }

            _session.SetServices(result.Value);
            Text.UseCulture(result.Value.Salon.Culture);
            OnPropertyChanged(nameof(SalonName));
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Lead));
        }

        ErrorMessage = null;
        BuildChips();
        Rebuild();
    }

    public Task RetryAsync()
    {
        return LoadAsync();
    }

    /// <summary>
    /// A chip of the first row chooses it and all of it (a second row starts at "All Hair"); a chip of the second row
    /// narrows the chosen category to a subcategory, or widens it again.
    /// </summary>
    public void SelectChip(FilterChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (chip.IsSecondRow)
        {
            _selectedSubcategory = chip.Subcategory;
            MarkSelected(_subchips, chip.Key);
            Rebuild();
            return;
        }

        _selectedChipKey = chip.Key;
        _selectedSubcategory = null;
        MarkSelected(_chips, chip.Key);
        BuildSubchips();
        Rebuild();
    }

    public void ClearFilters()
    {
        _searchText = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        var all = _chips.FirstOrDefault(c => string.Equals(c.Key, FilterChip.AllKey, StringComparison.Ordinal));
        if (all is not null)
        {
            SelectChip(all);
        }
        else
        {
            Rebuild();
        }
    }

    public async Task TapRowAsync(ServiceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.OnlyOption is { } only)
        {
            await ChooseServiceAsync(only).ConfigureAwait(true);
            return;
        }

        row.IsExpanded = !row.IsExpanded;
        if (row.IsExpanded)
        {
            _expanded.Add(row.Key);
        }
        else
        {
            _expanded.Remove(row.Key);
        }
    }

    public async Task ChooseServiceAsync(ServiceOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (IsAdding)
        {
            if (!_session.AddService(option.ServiceId))
            {
                Message = Text[TextKeys.ServicesFull];
                return;
            }
        }
        else
        {
            _session.StartVisit(option.ServiceId);
        }

        IsAdding = false;
        await _navigator.ShowStaffAsync().ConfigureAwait(true);
    }

    public async Task BackToBookingAsync()
    {
        _session.IsAdding = false;
        IsAdding = false;
        await _navigator.ShowTimeAsync().ConfigureAwait(true);
    }

    private List<ServiceItem> OfferedServices()
    {
        return IsAdding ? _session.Services.Where(s => !_session.Contains(s.Id)).ToList() : _session.Services.ToList();
    }

    private static void MarkSelected(IReadOnlyList<FilterChip> chips, string key)
    {
        foreach (var each in chips)
        {
            each.IsSelected = string.Equals(each.Key, key, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The top-level category a service belongs to: the parent its subcategory names (ADR 0119), else its own
    /// category; null for none. A server from before ADR 0119 names no parent, so every category is top-level.
    /// </summary>
    private static string? TopOf(ServiceItem service)
    {
        return !string.IsNullOrWhiteSpace(service.ParentCategoryName) ? service.ParentCategoryName
            : !string.IsNullOrWhiteSpace(service.CategoryName) ? service.CategoryName
            : null;
    }

    /// <summary>The subcategory a service is filed under; null for a service in a top-level category or in none.</summary>
    private static string? SubcategoryOf(ServiceItem service)
    {
        return !string.IsNullOrWhiteSpace(service.ParentCategoryName) && !string.IsNullOrWhiteSpace(service.CategoryName) ? service.CategoryName : null;
    }

    /// <summary>One row per service, the options of one service sharing theirs: what a chip counts.</summary>
    private static string RowKeyOf(ServiceItem service)
    {
        return string.IsNullOrWhiteSpace(service.VariantGroup) ? service.Id.ToString() : "group:" + service.VariantGroup;
    }

    private void BuildChips()
    {
        var services = _session.Services;
        var chips = new List<FilterChip> { new(FilterChip.AllKey, Text[TextKeys.ServicesAll], null, false) };
        if (services.Any(s => s.IsPopular))
        {
            chips.Add(new FilterChip(FilterChip.PopularKey, Text[TextKeys.ServicesPopular], null, false));
        }

        // The list comes in the salon's order, each category's own services before its subcategories': a category's
        // place is where it first comes.
        foreach (var category in services.Select(TopOf).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            chips.Add(new FilterChip(FilterChip.CategoryPrefix + category, category, category, false));
        }

        if (!chips.Exists(c => string.Equals(c.Key, _selectedChipKey, StringComparison.Ordinal)))
        {
            _selectedChipKey = FilterChip.AllKey;
            _selectedSubcategory = null;
        }

        MarkSelected(chips, _selectedChipKey);
        Chips = chips;
        BuildSubchips();
    }

    /// <summary>The second row for the chosen category, from every service (the search does not change it, only its counts).</summary>
    private void BuildSubchips()
    {
        var category = SelectedChip()?.Category;
        var subcategories = category is null
            ? []
            : _session.Services
                .Where(s => string.Equals(TopOf(s), category, StringComparison.Ordinal))
                .Select(SubcategoryOf)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToList();
        if (subcategories.Count == 0)
        {
            _selectedSubcategory = null;
            Subchips = [];
            return;
        }

        if (_selectedSubcategory is not null && !subcategories.Contains(_selectedSubcategory, StringComparer.Ordinal))
        {
            _selectedSubcategory = null;
        }

        var chips = new List<FilterChip> { new(FilterChip.AllInPrefix + category, Text.Format(TextKeys.ServicesAllIn, category), category, false, null, true) };
        chips.AddRange(subcategories.Select(sub => new FilterChip(FilterChip.SubcategoryPrefix + sub, sub, category, false, sub, true)));
        MarkSelected(chips, chips.First(c => string.Equals(c.Subcategory, _selectedSubcategory, StringComparison.Ordinal)).Key);
        Subchips = chips;
    }

    private FilterChip? SelectedChip()
    {
        return _chips.FirstOrDefault(c => string.Equals(c.Key, _selectedChipKey, StringComparison.Ordinal));
    }

    private void Rebuild()
    {
        if (!_session.HasServices)
        {
            Rows = [];
            return;
        }

        var chip = SelectedChip();
        var found = OfferedServices().Where(s => MatchesSearch(s, _searchText.Trim())).ToList();
        Count(found);

        var matching = found.Where(s => PassesChip(s, chip) && PassesSubcategory(s)).ToList();

        // A category with subcategories, none of them chosen: its own services first, then each subcategory's under
        // its name (ADR 0114). Every other choice is one run without headings.
        if (chip?.Category is not null && _subchips.Count > 0 && _selectedSubcategory is null)
        {
            var rows = Group([.. matching.Where(s => SubcategoryOf(s) is null)], null);
            foreach (var sub in _subchips.Select(c => c.Subcategory).OfType<string>())
            {
                rows.AddRange(Group([.. matching.Where(s => string.Equals(SubcategoryOf(s), sub, StringComparison.Ordinal))], sub));
            }

            Rows = rows;
            return;
        }

        Rows = Group(matching, null);
    }

    /// <summary>Every chip of both rows counts the rows it would show among the services found by the search (ADR 0114).</summary>
    private void Count(List<ServiceItem> found)
    {
        foreach (var chip in _chips.Concat(_subchips))
        {
            var count = found.Where(s => PassesChip(s, chip) && (chip.Subcategory is null || string.Equals(SubcategoryOf(s), chip.Subcategory, StringComparison.Ordinal)))
                .Select(RowKeyOf)
                .Distinct(StringComparer.Ordinal)
                .Count();
            chip.SetCount(count, Text.Format(count == 1 ? TextKeys.ServicesChipCountOne : TextKeys.ServicesChipCountMany, count, chip.Label));
        }
    }

    private static bool PassesChip(ServiceItem service, FilterChip? chip)
    {
        if (chip is null || string.Equals(chip.Key, FilterChip.AllKey, StringComparison.Ordinal))
        {
            return true;
        }

        if (string.Equals(chip.Key, FilterChip.PopularKey, StringComparison.Ordinal))
        {
            return service.IsPopular;
        }

        return string.Equals(TopOf(service), chip.Category, StringComparison.Ordinal);
    }

    private bool PassesSubcategory(ServiceItem service)
    {
        return _selectedSubcategory is null || string.Equals(SubcategoryOf(service), _selectedSubcategory, StringComparison.Ordinal);
    }

    private static bool MatchesSearch(ServiceItem service, string search)
    {
        if (search.Length == 0)
        {
            return true;
        }

        // Case and accents aside: "zel" finds "Żel", "MANI" finds "Manicure". Folded by hand, because Polish collation
        // keeps Ż and Ł letters of their own.
        var folded = Fold(search);
        return new[] { service.Name, service.VariantGroup, service.VariantLabel, service.Description, service.CategoryName, service.ParentCategoryName }
            .Any(field => !string.IsNullOrEmpty(field) && Fold(field).Contains(folded, StringComparison.Ordinal));
    }

    private static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(c switch
            {
                'ł' or 'Ł' => 'L',
                _ => char.ToUpperInvariant(c),
            });
        }

        return builder.ToString();
    }

    /// <param name="heading">The subcategory heading of this run, put on its first row; null for none.</param>
    private List<ServiceRow> Group(List<ServiceItem> services, string? heading)
    {
        var rows = new List<ServiceRow>();
        var groups = new Dictionary<string, List<ServiceItem>>(StringComparer.Ordinal);
        var order = new List<(string? Group, ServiceItem Service)>();

        foreach (var service in services)
        {
            if (string.IsNullOrWhiteSpace(service.VariantGroup))
            {
                order.Add((null, service));
                continue;
            }

            if (!groups.TryGetValue(service.VariantGroup, out var members))
            {
                members = [];
                groups[service.VariantGroup] = members;
                order.Add((service.VariantGroup, service));
            }

            members.Add(service);
        }

        foreach (var (group, service) in order)
        {
            var first = rows.Count == 0 ? heading : null;
            if (group is null || groups[group].Count == 1)
            {
                rows.Add(SingleRow(service, first));
            }
            else
            {
                rows.Add(GroupRow(group, groups[group], first));
            }
        }

        return rows;
    }

    private ServiceRow SingleRow(ServiceItem service, string? heading)
    {
        var option = Option(service, service.Name);
        return new ServiceRow(service.Id.ToString(), service.Name, service.Description, option.PriceText, option.DurationText, [option], null, false)
        {
            PhotoUrl = _session.ResolveUrl(service.PhotoUrl),
            Heading = heading,
        };
    }

    private ServiceRow GroupRow(string group, List<ServiceItem> members, string? heading)
    {
        var key = "group:" + group;
        var options = members.Select(m => Option(m, string.IsNullOrWhiteSpace(m.VariantLabel) ? m.Name : m.VariantLabel)).ToList();
        var duration = DisplayFormats.MinutesRange(Text, members.Min(m => m.DurationMinutes), members.Max(m => m.DurationMinutes));
        var summary = Text.Format(TextKeys.ServicesOptions, options.Count);

        // No description on a group's row, as on the web (ADR 0118): one option's words are not the group's. Each
        // option keeps its own in ServiceOption.Description. The picture is the first option's that has one, as on
        // the web (ADR 0100).
        return new ServiceRow(key, group, null, GroupPrice(members), duration, options, summary, _expanded.Contains(key))
        {
            PhotoUrl = members.Select(m => _session.ResolveUrl(m.PhotoUrl)).FirstOrDefault(u => u is not null),
            Heading = heading,
        };
    }

    /// <summary>
    /// The web's words for a row of options (ADR 0119): its cheapest to its dearest price, "£9.00 – £14.00", or the one
    /// price they share. Where an option's people charge differently and the server does not say the dearest
    /// (a server from before ADR 0119), the top is not known: "from" the cheapest, as before.
    /// </summary>
    private string GroupPrice(List<ServiceItem> members)
    {
        var currency = _session.Currency;
        var lowest = members.Min(m => m.Price);
        if (members.Exists(m => m.PriceIsFrom && m.HighestPrice is null))
        {
            return DisplayFormats.Price(Text, lowest, currency, true);
        }

        var dearest = members.Max(m => m.PriceIsFrom && m.HighestPrice is { } highest ? Math.Max(highest, m.Price) : m.Price);
        var from = DisplayFormats.Money(lowest, currency, Text.Culture);
        return dearest == lowest ? from : Text.Format(TextKeys.PriceRange, from, DisplayFormats.Money(dearest, currency, Text.Culture));
    }

    private ServiceOption Option(ServiceItem service, string label)
    {
        return new ServiceOption(
            service.Id,
            service.Name,
            label,
            service.Description,
            DisplayFormats.Price(Text, service.Price, _session.Currency, service.PriceIsFrom),
            DisplayFormats.Minutes(Text, service.DurationMinutes),
            service.IsPopular);
    }
}