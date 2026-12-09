#if DEBUG && WINDOWS
using Microsoft.Maui.Handlers;

namespace Salon.Mobile.Shots;

/// <summary>
/// <c>--large-text</c> with <c>--shots</c>: every label, button and field drawn 1.3 times larger, as a phone set to a
/// larger text size draws them, so the pictures show where words wrap or are cut. A picture run cannot change the
/// desk's own text size; this stands in for it, on Windows and in Debug builds only.
/// </summary>
internal static class LargeText
{
    public const string Argument = "--large-text";

    public const double Scale = 1.3;

    public static bool IsOn { get; } = ShotRun.IsOn && Environment.GetCommandLineArgs().Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    public static void Apply()
    {
        if (!IsOn)
        {
            return;
        }

        LabelHandler.Mapper.AppendToMapping(nameof(ILabel.Font), (handler, label) => handler.PlatformView.FontSize = Size(label.Font));
        ButtonHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, button) => handler.PlatformView.FontSize = Size(((ITextStyle)button).Font));
        EntryHandler.Mapper.AppendToMapping(nameof(IEntry.Font), (handler, entry) => handler.PlatformView.FontSize = Size(entry.Font));
    }

    private static double Size(Microsoft.Maui.Font font)
    {
        return (font.Size > 0 ? font.Size : 15) * Scale;
    }
}
#endif
