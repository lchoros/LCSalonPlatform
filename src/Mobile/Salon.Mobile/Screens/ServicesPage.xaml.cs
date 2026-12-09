using Salon.Mobile.Core.Screens.Services;
using Salon.Mobile.Screens.Parts;

namespace Salon.Mobile.Screens;

public partial class ServicesPage : ContentPage
{
    public ServicesPage(ServicesScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();
        CloseReadingButton.Command = new Command(async () => await Sheet.HideAsync(ReadingSheet));
    }

    /// <summary>The screen, for bindings inside item templates (RelativeSource to this page).</summary>
    public ServicesScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Screen.LoadAsync();
    }

    protected override void OnDisappearing()
    {
        ReadingSheet.IsVisible = false;
        base.OnDisappearing();
    }

    /// <summary>Android's back closes the sheet first, then leaves "add" mode for the booking.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (ReadingSheet.IsVisible)
        {
            _ = Sheet.HideAsync(ReadingSheet);
            return true;
        }

        if (Screen.IsAdding)
        {
            Screen.BackToBookingCommand.Execute(null);
            return true;
        }

        return base.OnBackButtonPressed();
    }

    /// <summary>What the salon wrote about a service, all of it, in the white sheet ("More" under its row).</summary>
    internal Task ShowDescriptionAsync(ServiceRow row)
    {
        return Sheet.ShowAsync(ReadingSheet, row);
    }

    internal Task HideDescriptionAsync()
    {
        return Sheet.HideAsync(ReadingSheet);
    }

    private async void OnReadMore(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is ServiceRow row)
        {
            await ShowDescriptionAsync(row);
        }
    }

    private async void OnCloseReading(object? sender, TappedEventArgs e)
    {
        await HideDescriptionAsync();
    }

    private async void OnChooseFromReading(object? sender, EventArgs e)
    {
        if (ReadingSheet.BindingContext is ServiceRow { OnlyOption: { } option })
        {
            await Sheet.HideAsync(ReadingSheet);
            Screen.ChooseServiceCommand.Execute(option);
        }
    }
}