#if WINDOWS
using Microsoft.Maui.Platform;
using WinBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;

namespace Salon.Mobile.Look;

/// <summary>
/// The tick inside a ticked box on Windows takes <c>OnBrand</c>, as words on a button do (ADR 0127). MAUI colours the
/// box with the brand but leaves WinUI's own tick, which stays near-white: fine on the purple, 2.3 to 1 on the pale
/// purple of the dark page. One brush for every box, recoloured with the rest of the app's colours.
/// </summary>
internal static class WindowsTick
{
    private static readonly string[] Keys =
    [
        "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver",
        "CheckBoxCheckGlyphForegroundCheckedPressed", "CheckBoxCheckGlyphForegroundCheckedDisabled",
    ];

    private static WinBrush? _brush;

    private static WinBrush Brush => _brush ??= new WinBrush(Microsoft.UI.Colors.White);

    /// <summary>Before MAUI's own colouring of the box, which refreshes the box's theme resources after it.</summary>
    public static void Wear(Microsoft.UI.Xaml.Controls.CheckBox box)
    {
        foreach (var key in Keys)
        {
            box.Resources[key] = Brush;
        }
    }

    /// <summary>On the UI thread, whenever the app's colours change.</summary>
    public static void Colour(Color onBrand)
    {
        Brush.Color = onBrand.ToWindowsColor();
    }
}
#endif