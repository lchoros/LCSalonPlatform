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
/// so nobody is left out for being busy at a time the client has not picked yet. One call, nothing more.
/// </summary>
/// <remarks>
/// The step names no price and no length (the owner, 2026-12-08; ADR 0104, amended): the service by its name, the
/// people as faces. A person's own price is said on the time screen once they are chosen, and in the total.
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

    /// <summary>The service the answer is for, by its name alone.</summary>
    public string ServiceName
    {
        get => _serviceName;
        private set => SetProperty(ref _serviceName, value);
    }

    /// <summary>"Step 1 of 3" (<see cref="BookingSteps"/>).</summary>
    public string StepText => BookingSteps.Text(Text, BookingSteps.Staff);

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
        OnPropertyChanged(nameof(StepText));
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

        IsBusy = false;
        _partIndex = index;
        Show(answer.Parts[index], index);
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

    private void Show(VisitPartItem part, int index)
    {
        Title = index == 0 ? Text[TextKeys.StaffTitle] : Text.Format(TextKeys.StaffTitleFor, part.Name);
        ServiceName = part.Name;

        var choices = new List<StaffChoice> { new(BookingApi.AnyStaff, Text[TextKeys.StaffAnyone], null, true) };
        choices.AddRange(part.Staff.Select(person => new StaffChoice(person.Id.ToString(), person.Name, _session.ResolveUrl(person.PhotoUrl), false)));
        Choices = choices;
    }

    private void Clear()
    {
        _partIndex = -1;
        IsBusy = false;
        ErrorMessage = null;
        Title = string.Empty;
        ServiceName = string.Empty;
        Choices = [];
    }
}

/// <summary>One face on the staff step: a person, or "Anyone available" (<see cref="IsAnyone"/>), the name underneath.</summary>
/// <param name="Value">What the answer sends: the person's id, or "any".</param>
/// <param name="PhotoUrl">The person's picture on the salon's host; null where there is none (the initial is shown).</param>
public sealed record StaffChoice(string Value, string Name, Uri? PhotoUrl, bool IsAnyone);