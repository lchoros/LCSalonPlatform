namespace Salon.Mobile.Look;

/// <summary>
/// How much larger than ordinary the phone draws words (1 for ordinary), so that a layout sized in code can grow with
/// them as the words themselves do (ADR 0129). A picture run with <c>--large-text</c> counts as 1.3 on Windows.
/// </summary>
internal static class TextScale
{
    public static double Current
    {
        get
        {
#if ANDROID
            return Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1;
#elif IOS || MACCATALYST
            return (double)UIKit.UIFontMetrics.DefaultMetrics.GetScaledValue(1);
#elif WINDOWS
            var desk = new Windows.UI.ViewManagement.UISettings().TextScaleFactor;
            return Shots.LargeText.IsOn ? desk * Shots.LargeText.Scale : desk;
#else
            return 1;
#endif
        }
    }
}