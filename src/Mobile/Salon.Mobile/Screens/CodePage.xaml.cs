using Salon.Mobile.Core.Screens.Code;

namespace Salon.Mobile.Screens;

public partial class CodePage : ContentPage
{
    public CodePage(CodeScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();

        // Back is a step back in the flow (the details, as typed); the code already sent stays valid until it runs out.
        BackButton.Command = new Command(async () => await Shell.Current.GoToAsync(".."));
    }

    public CodeScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Screen.LoadAsync();
        CodeEntry.Focus();
    }
}