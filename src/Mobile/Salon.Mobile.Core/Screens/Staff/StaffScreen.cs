using System.Windows.Input;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Booking;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Mvvm;
using Salon.Mobile.Core.Navigation;

namespace Salon.Mobile.Core.Screens.Staff;

/// <summary>
/// The staff step after the service (ADR 0104): "Who would you like?" for the first service of the visit whose answer
/// is owed, with "Anyone available" first and then each person who offers it. A tap answers and goes on to the time
/// screen. Where there is nothing to ask (one person or nobody offers it, or it is answered already) the step goes on
/// by itself. The server decides who offers what: the step reads it from an availability answer asked without a time,
/// so nobody is left out for being busy at a time the client has not picked yet.
/// </summary>
/// <remarks>
/// The API names each person but not their own price and length (<see cref="StaffItem"/>). Where people charge
/// differently (the part's price is "from") the step asks availability once more per person, with that person chosen,
/// and reads the part's price and length from it; a person whose answer does not come is still offered, without a
/// price. Where everybody charges the same nothing more is asked.
/// </remarks>
public sealed class StaffScreen : ObservableObject
{
    private readonly IBookingApi _api;
    private readonly INavigator _navigator;
    private readonly BookingSession _session;

    private int _load;
    private int _partIndex = -1;
    private bool _isBusy;
    private string? _errorMessage;
    private string _title = string.Empty;
    private string _serviceName = string.Empty;
    private string _priceText = string.Empty;
    private string _durationText = string.Empty;
    private IReadOnlyList<StaffChoice> _choices = [];

    public StaffScreen(IBookingApi api, INavigator navigator, BookingSession session, IAppText text)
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
        ChooseCommand = new AsyncCommand<StaffChoice>(ChooseAsync);
        BackCommand = new AsyncCommand(BackAsync);
    }

    /// <summary>The app's words (<see cref="TextKeys"/>).</summary>
    public IAppText Text { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>The question could not be asked (offline, refused): the screen says so, with <see cref="RetryCommand"/>.</summary>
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

    /// <summary>"Who would you like?", or "Who would you like for Colour?" for a service added to the visit.</summary>
    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    /// <summary>The service in the grey card.</summary>
    public string ServiceName
    {
        get => _serviceName;
        private set => SetProperty(ref _serviceName, value);
    }

    /// <summary>"£45.00", or "from £60.00" where people charge differently.</summary>
    public string PriceText
    {
        get => _priceText;
        private set => SetProperty(ref _priceText, value);
    }

    /// <summary>"45 min".</summary>
    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    /// <summary>"Anyone available" first, then each person who offers the service, in the server's order.</summary>
    public IReadOnlyList<StaffChoice> Choices
    {
        get => _choices;
        private set => SetProperty(ref _choices, value);
    }

    public ICommand LoadCommand { get; }

    public ICommand RetryCommand { get; }

    /// <summary>Parameter: a <see cref="StaffChoice"/>.</summary>
    public ICommand ChooseCommand { get; }

    /// <summary>Back to the list the service was picked from, without it.</summary>
    public ICommand BackCommand { get; }

    /// <summary>Call when the screen appears: asks the server who offers the service, or moves on when there is nothing to ask.</summary>
    public async Task LoadAsync()
    {
        var load = ++_load;
        if (_session.Parts.Count == 0)
        {
            Clear();
            await _navigator.ShowServicesAsync().ConfigureAwait(true);
            return;
        }

        // A screen from the visit before must not show while this one's answer is on its way.
        if (_partIndex < 0 || _partIndex >= _session.Parts.Count || _session.Parts[_partIndex].Staff is not null)
        {
            Clear();
        }

        IsBusy = true;
        ErrorMessage = null;
        var parts = _session.Parts.ToList();
        var result = await _api.GetAvailabilityAsync(new AvailabilityRequest(parts)).ConfigureAwait(true);
        if (load != _load)
        {
            return;
        }

        if (!result.IsOk)
        {
            IsBusy = false;
            ErrorMessage = ScreenText.Failure(Text, result);
            return;
        }

        var answer = result.Value;
        var index = OwedIndex(parts, answer);
        if (index < 0)
        {
            IsBusy = false;
            Clear();
            await _navigator.ShowTimeAsync().ConfigureAwait(true);
            return;
        }

        var part = answer.Parts[index];
        var offers = part.PriceIsFrom ? await OffersAsync(parts, index, part.Staff).ConfigureAwait(true) : [];
        if (load != _load)
        {
            return;
        }

        IsBusy = false;
        _partIndex = index;
        Show(answer, part, index, offers);
    }

    public Task RetryAsync()
    {
        return LoadAsync();
    }

    public async Task ChooseAsync(StaffChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (_partIndex < 0 || _partIndex >= _session.Parts.Count)
        {
            return;
        }

        _session.SetStaff(_partIndex, choice.Value);
        _load++;
        Clear();
        await _navigator.ShowTimeAsync().ConfigureAwait(true);
    }

    public async Task BackAsync()
    {
        _load++;
        var index = _partIndex;
        Clear();
        if (index > 0 && index < _session.Parts.Count)
        {
            // An added service (ADR 0095): it goes, and the list that adds comes back; the day and time stay.
            _session.RemovePartAt(index);
            _session.IsAdding = true;
        }
        else
        {
            _session.Reset();
        }

        await _navigator.ShowServicesAsync().ConfigureAwait(true);
    }

    /// <summary>The first part the server says still needs an answer; -1 when none does.</summary>
    private static int OwedIndex(List<VisitPartRequest> asked, Availability answer)
    {
        for (var i = 0; i < answer.Parts.Count && i < asked.Count; i++)
        {
            if (answer.Parts[i].NeedsStaffChoice && asked[i].Staff is null)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Each person's own price and length, read from the part with that person chosen; one call each, together.</summary>
    private async Task<Dictionary<Guid, VisitPartItem>> OffersAsync(List<VisitPartRequest> parts, int index, IReadOnlyList<StaffItem> people)
    {
        var calls = people.Select(async person =>
        {
            var asked = parts.Take(index + 1).ToList();
            asked[index] = asked[index] with { Staff = person.Id.ToString() };
            var result = await _api.GetAvailabilityAsync(new AvailabilityRequest(asked)).ConfigureAwait(true);
            return (person.Id, Part: result.IsOk && index < result.Value.Parts.Count && result.Value.Parts[index].StaffId == person.Id ? result.Value.Parts[index] : null);
        });

        var answers = await Task.WhenAll(calls).ConfigureAwait(true);
        return answers.Where(a => a.Part is not null).ToDictionary(a => a.Id, a => a.Part!);
    }

    private void Show(Availability answer, VisitPartItem part, int index, Dictionary<Guid, VisitPartItem> offers)
    {
        Title = index == 0 ? Text[TextKeys.StaffTitle] : Text.Format(TextKeys.StaffTitleFor, part.Name);
        ServiceName = part.Name;
        PriceText = DisplayFormats.Price(Text, part.Price, answer.Currency, part.PriceIsFrom);
        DurationText = DisplayFormats.Minutes(Text, part.DurationMinutes);

        var choices = new List<StaffChoice>
        {
            new(BookingApi.AnyStaff, Text[TextKeys.StaffAnyone], Text[TextKeys.StaffAnyoneLead], null, true, null, null),
        };
        foreach (var person in part.Staff)
        {
            var own = offers.GetValueOrDefault(person.Id);
            choices.Add(new StaffChoice(
                person.Id.ToString(),
                person.Name,
                null,
                _session.ResolveUrl(person.PhotoUrl),
                false,
                own is null ? null : DisplayFormats.Price(Text, own.Price, answer.Currency, false),
                own is null ? null : DisplayFormats.Minutes(Text, own.DurationMinutes)));
        }

        Choices = choices;
    }

    private void Clear()
    {
        _partIndex = -1;
        IsBusy = false;
        ErrorMessage = null;
        Title = string.Empty;
        ServiceName = string.Empty;
        PriceText = string.Empty;
        DurationText = string.Empty;
        Choices = [];
    }
}

/// <summary>One answer on the staff step: a person, or "Anyone available" (<see cref="IsAnyone"/>).</summary>
/// <param name="Value">What the answer sends: the person's id, or "any".</param>
/// <param name="Lead">The line under the name: "The first free person" under "Anyone available"; null under a person.</param>
/// <param name="PhotoUrl">The person's picture on the salon's host; null where there is none.</param>
/// <param name="PriceText">That person's own price where people charge differently; null otherwise.</param>
/// <param name="DurationText">That person's own length, beside <see cref="PriceText"/>; null otherwise.</param>
public sealed record StaffChoice(string Value, string Name, string? Lead, Uri? PhotoUrl, bool IsAnyone, string? PriceText, string? DurationText);