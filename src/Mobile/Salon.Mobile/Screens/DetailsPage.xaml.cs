using Salon.Mobile.Core.Screens.Details;

namespace Salon.Mobile.Screens;

public partial class DetailsPage : ContentPage
{
    public DetailsPage(DetailsScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();

        // Back is a step back in the flow (the time screen, as chosen); the screen model has nothing to say about it.
        BackButton.Command = new Command(async () => await Shell.Current.GoToAsync(".."));
    }

    public DetailsScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Screen.LoadAsync();
    }

    private void OnConsentTapped(object? sender, TappedEventArgs e)
    {
        Screen.MarketingConsent = !Screen.MarketingConsent;
    }
}