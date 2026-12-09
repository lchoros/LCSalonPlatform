using Salon.Mobile.Core.Look;

namespace Salon.Mobile.Look;

/// <summary>
/// Puts the app's colours on it: the page's for the phone's light or dark setting (ADR 0127) and the salon's button
/// colour in that setting's shades (ADR 0122). <see cref="SalonLook.Resources"/> replace the keys of
/// <c>Resources/Styles/Colors.xaml</c> in the application's own resources at start-up, whenever the salon's answer
/// changes the colour, and whenever the phone switches between light and dark while the app is open. Every page and
/// style names those keys as <c>{DynamicResource ...}</c>, so pages already built follow at once. Done on the UI thread.
/// </summary>
internal static class SalonColours
{
    public static void Wear(Application app, SalonLook look)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(look);
        look.FollowPhone(ThemeOf(app.RequestedTheme));
        Put(app.Resources, look.Resources, look.Theme);
        look.Changed += (_, _) =>
        {
            var resources = look.Resources;
            var page = look.Page;
            var theme = look.Theme;
            OnUiThread(app, () =>
            {
                Put(app.Resources, resources, theme);
                SystemBars.Follow(page, theme);
            });
        };
        app.RequestedThemeChanged += (_, e) => OnUiThread(app, () => look.FollowPhone(ThemeOf(e.RequestedTheme)));
    }

    /// <summary>MAUI's own answer: dark only when the phone (or, in a picture run, the run) says dark.</summary>
    public static PhoneTheme ThemeOf(AppTheme theme)
    {
        return theme == AppTheme.Dark ? PhoneTheme.Dark : PhoneTheme.Light;
    }

    private static void OnUiThread(Application app, Action action)
    {
        if (app.Dispatcher.IsDispatchRequired)
        {
            app.Dispatcher.Dispatch(action);
            return;
        }

        action();
    }

    private static void Put(ResourceDictionary resources, IReadOnlyList<KeyValuePair<string, string>> colours, PhoneTheme theme)
    {
        foreach (var (key, hex) in colours)
        {
            resources[key] = Color.FromArgb(hex);
        }

        resources[BrandFills.EdgeWidthKey] = BrandFills.EdgeWidth(theme);

#if WINDOWS
        WindowsTick.Colour((Color)resources[nameof(BrandFills.TickMark)]);
#endif
    }
}