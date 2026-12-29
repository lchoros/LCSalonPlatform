using System.ComponentModel;
using Salon.Mobile.Core.Screens.Code;

namespace Salon.Mobile.Screens;

public partial class CodePage : ContentPage
{
    private readonly IDispatcherTimer _countdown;

    public CodePage(CodeScreen screen)
    {
        Screen = screen;
        BindingContext = screen;
        InitializeComponent();

        // Back is a step back in the flow (the details, as typed); the code already sent stays valid until it runs out.
        BackButton.Command = new Command(async () => await Shell.Current.GoToAsync(".."));

        // Once a second while the page is shown: the wait until "Send again" is ready (ADR 0172).
        _countdown = Dispatcher.CreateTimer();
        _countdown.Interval = TimeSpan.FromSeconds(1);
        _countdown.Tick += (_, _) => Screen.Tick();
    }

    public CodeScreen Screen { get; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Screen.PropertyChanged += OnScreenChanged;
        _countdown.Start();
        await Screen.LoadAsync();
        CodeEntry.Focus();
    }

    protected override void OnDisappearing()
    {
        _countdown.Stop();
        Screen.PropertyChanged -= OnScreenChanged;
        base.OnDisappearing();
    }

    /// <summary>A screen reader stays on the button that was pressed, so what came of it is read out. The countdown is not.</summary>
    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        var words = e.PropertyName switch
        {
            nameof(CodeScreen.AgainMessage) => Screen.AgainMessage,
            nameof(CodeScreen.Message) => Screen.Message,
            _ => null,
        };
        if (!string.IsNullOrEmpty(words))
        {
            SemanticScreenReader.Default.Announce(words);
        }
    }
}