using System.ComponentModel;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Look;
using Salon.Mobile.Core.Screens.Time;
using Salon.Mobile.Look;
using Salon.Mobile.Screens.Parts;

namespace Salon.Mobile.Screens;

public partial class TimePage : ContentPage
{
    public TimePage(TimeScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        Resources[DayTileWidth] = WholeDays.Tile;
        InitializeComponent();
        LeaveButton.Command = new Command(async () => await AskToLeaveAsync());
        DayRow.SizeChanged += (_, _) => FitDays();
    }

    /// <summary>The resource each day tile takes its width from (ADR 0129).</summary>
    private const string DayTileWidth = nameof(DayTileWidth);

    private int _daysShown = 1;

    /// <summary>The screen, for bindings inside item templates (RelativeSource to this page).</summary>
    public TimeScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Screen.PropertyChanged += OnScreenChanged;
        await Screen.LoadAsync();
    }

    protected override void OnDisappearing()
    {
        Screen.PropertyChanged -= OnScreenChanged;
        StaffSheetView.IsVisible = false;
        base.OnDisappearing();
    }

    /// <summary>Android's back closes the sheet first; otherwise it is the cross, which asks before leaving.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (Screen.IsStaffSheetOpen)
        {
            Screen.CloseStaffChoiceCommand.Execute(null);
        }
        else
        {
            _ = AskToLeaveAsync();
        }

        return true;
    }

    /// <summary>"Discard booking?" in the salon's words; only a yes reaches the screen's LeaveCommand.</summary>
    private async Task AskToLeaveAsync()
    {
        var text = Screen.Text;
        var leave = await DisplayAlertAsync(text[TextKeys.TimeDiscardTitle], text[TextKeys.TimeDiscardText], text[TextKeys.TimeDiscardYes], text[TextKeys.TimeDiscardStay]);
        if (leave)
        {
            Screen.LeaveCommand.Execute(null);
        }
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TimeScreen.StaffSheet):
                Dispatcher.Dispatch(async () =>
                {
                    if (Screen.StaffSheet is { } sheet)
                    {
                        await Sheet.ShowAsync(StaffSheetView, sheet);
                    }
                    else
                    {
                        await Sheet.HideAsync(StaffSheetView);
                    }
                });
                break;

            // Each answer is a new list, which starts at its beginning: bring the chosen day and time back into
            // sight (the web's booking-slots.js does the same after a tap).
            case nameof(TimeScreen.Days):
                Dispatcher.Dispatch(ShowChosenDay);
                break;
            case nameof(TimeScreen.Times):
                Dispatcher.Dispatch(async () => await BringIntoSight(TimeStrip, TimeRow, c => c is TimeSlotModel { IsChosen: true }, ScrollToPosition.Center));
                break;

            // Continue or Add was tapped while a card's "who with" is owed: show that card.
            case nameof(TimeScreen.HighlightedCard):
                if (Screen.HighlightedCard is { } card)
                {
                    Dispatcher.Dispatch(async () => await BringIntoSight(CardScroll, CardList, c => ReferenceEquals(c, card), ScrollToPosition.MakeVisible));
                }

                break;
        }
    }

    /// <summary>
    /// A whole number of days across the row's width (ADR 0129): the row is the screen's width less its margins, so the
    /// fit is taken from the row's own width plus them (each tile carries half a gap at each side). Then the chosen day is put back in sight on a whole-day edge.
    /// </summary>
    private void FitDays()
    {
        if (DayRow.Width <= 0)
        {
            return;
        }

        var (count, tile) = WholeDays.Fit(DayRow.Width + (2 * WholeDays.RowMargin), WholeDays.MinimumTile(TextScale.Current));
        if (count == _daysShown && Resources[DayTileWidth] is double shown && Math.Abs(shown - tile) < 0.01)
        {
            return;
        }

        _daysShown = count;
        Resources[DayTileWidth] = tile;
        Dispatcher.Dispatch(ShowChosenDay);
    }

    /// <summary>The chosen day whole and as near the middle as the ends allow, its first day at the row's left edge.</summary>
    private void ShowChosenDay()
    {
        var days = Screen.Days;
        if (days.Count == 0)
        {
            return;
        }

        var chosen = days.ToList().FindIndex(d => d.IsSelected);
        DayRow.ScrollTo(WholeDays.FirstShown(chosen, days.Count, _daysShown), position: ScrollToPosition.Start, animate: false);
    }

    private static async Task BringIntoSight(ScrollView scroller, Layout row, Func<object?, bool> wanted, ScrollToPosition position)
    {
        var element = row.Children.OfType<Element>().FirstOrDefault(child => wanted(child.BindingContext));
        if (element is not null)
        {
            await scroller.ScrollToAsync(element, position, animated: position == ScrollToPosition.MakeVisible);
        }
    }
}