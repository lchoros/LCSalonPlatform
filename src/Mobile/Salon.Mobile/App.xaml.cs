using Salon.Mobile.Core.Look;
using Salon.Mobile.Look;

namespace Salon.Mobile;

public partial class App : Application
{
    private readonly AppShell _shell;

    public App(AppShell shell, SalonLook look)
    {
        InitializeComponent();

        // Light theme only for now: the colours in Resources/Styles are the light ones.
        UserAppTheme = AppTheme.Light;

        // The salon's own button colour (ADR 0122): the one remembered from the last start, else the purple, until the
        // salon answers; then its own, whenever it changes.
        SalonColours.Wear(this, look);
        _shell = shell;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell);
#if WINDOWS
        // On a desk the window opens at a phone's size, so the screens are seen as they are meant to be.
        window.Width = 420;
        window.Height = 860;
#endif
#if DEBUG
        // --shots <folder>: a picture of every screen, then the app ends by itself (Shots/ShotRun.cs, ADR 0115).
        Shots.ShotRun.Start(window);
#endif
        return window;
    }
}