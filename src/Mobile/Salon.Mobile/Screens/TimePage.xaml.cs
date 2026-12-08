using System.ComponentModel;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Screens.Time;
using Salon.Mobile.Screens.Parts;

namespace Salon.Mobile.Screens;

public partial class TimePage : ContentPage
{
    public TimePage(TimeScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();
        LeaveButton.Command = new Command(async () => await AskToLeaveAsync());
    }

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
                Dispatcher.Dispatch(async () => await BringIntoSight(DayStrip, DayRow, c => c is DayModel { IsSelected: true }, ScrollToPosition.Center));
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

    private static async Task BringIntoSight(ScrollView scroller, Layout row, Func<object?, bool> wanted, ScrollToPosition position)
    {
        var element = row.Children.OfType<Element>().FirstOrDefault(child => wanted(child.BindingContext));
        if (element is not null)
        {
            await scroller.ScrollToAsync(element, position, animated: position == ScrollToPosition.MakeVisible);
        }
    }
}