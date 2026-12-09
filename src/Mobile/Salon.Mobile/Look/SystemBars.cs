using Salon.Mobile.Core.Look;

namespace Salon.Mobile.Look;

/// <summary>
/// Android's status bar and navigation bar follow the page (ADR 0127): the page's colour behind them and dark or light
/// icons on it, so a dark page has no purple or white band at the top. Elsewhere nothing: iOS draws its bars over the
/// page with the system's own icons, and the Windows build is for pictures. Not seen running (no phone or emulator here).
/// </summary>
internal static class SystemBars
{
    public static void Follow(PagePalette page, PhoneTheme theme)
    {
        ArgumentNullException.ThrowIfNull(page);
#if ANDROID
        var window = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window;
        if (window?.DecorView is not { } decor)
        {
            return;
        }

        var colour = Microsoft.Maui.Platform.ColorExtensions.ToPlatform(Color.FromArgb(page.Page));

        // Android 15 draws the app under the bars (edge to edge) and ignores a bar's own colour: what shows there is the
        // window's background. Before it, the bars take the colour themselves.
        decor.SetBackgroundColor(colour);
        if (!OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            window.SetStatusBarColor(colour);
            window.SetNavigationBarColor(colour);
        }

        if (AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor) is { } bars)
        {
            bars.AppearanceLightStatusBars = theme == PhoneTheme.Light;
            bars.AppearanceLightNavigationBars = theme == PhoneTheme.Light;
        }
#else
        _ = theme;
#endif
    }
}