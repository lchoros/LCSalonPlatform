using Salon.Mobile.Core.Look;
using Salon.Mobile.Look;

namespace Salon.Mobile;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly SalonLook _look;

    public App(AppShell shell, SalonLook look)
    {
        InitializeComponent();

#if DEBUG
        // A picture run is light, or dark with --dark, whatever the desk is set to, so its pictures never change with it.
        if (Shots.ShotRun.IsOn)
        {
            UserAppTheme = Shots.ShotRun.IsDark ? AppTheme.Dark : AppTheme.Light;
        }
#endif

        // The phone's light or dark setting (ADR 0127), followed while the app is open; and the salon's own button colour
        // (ADR 0122): the one remembered from the last start, else the purple, until the salon answers; then its own,
        // whenever it changes.
        SalonColours.Wear(this, look);
        _shell = shell;
        _look = look;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell);

        // Android's bars can only be coloured once there is an activity.
        window.Created += (_, _) => SystemBars.Follow(_look.Page, _look.Theme);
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