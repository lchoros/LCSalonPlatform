using Salon.Mobile.Core.Screens.Done;

namespace Salon.Mobile.Screens;

public partial class DonePage : ContentPage
{
    public DonePage(DoneScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();
    }

    public DoneScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Screen.LoadAsync();
    }

    /// <summary>The booking is made: back means a new one, never the code screen again.</summary>
    protected override bool OnBackButtonPressed()
    {
        Screen.BookAnotherCommand.Execute(null);
        return true;
    }
}