using Salon.Mobile.Core.Screens.Staff;

namespace Salon.Mobile.Screens;

public partial class StaffPage : ContentPage
{
    public StaffPage(StaffScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();
    }

    /// <summary>The screen, for bindings inside item templates (RelativeSource to this page).</summary>
    public StaffScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Screen.LoadAsync();
    }

    /// <summary>Android's back is the page's own way back: the list the service was picked from, without it.</summary>
    protected override bool OnBackButtonPressed()
    {
        Screen.BackCommand.Execute(null);
        return true;
    }
}