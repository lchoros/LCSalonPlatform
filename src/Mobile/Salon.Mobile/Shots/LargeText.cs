namespace Salon.Mobile.Shots;

/// <summary>
/// <c>--large-text</c> with <c>--shots</c>: every label, button and field drawn 1.3 times larger, as a phone set to a
/// larger text size draws them, so the pictures show where words wrap or are cut. <c>--large-text 1.5</c> (or another
/// factor) draws them that much larger: 1.5 is Android's next step above 1.3, 2 its largest (ADR 0134). A picture run
/// cannot change the desk's own text size; this stands in for it, on Windows and in Debug builds only.
/// </summary>
internal static class LargeText
{
    public const string Argument = "--large-text";

    public const double Usual = 1.3;

    public static bool IsOn { get; } = ShotRun.IsOn && Environment.GetCommandLineArgs().Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>How much larger: the number after <c>--large-text</c>, or 1.3.</summary>
    public static double Scale { get; } = Factor(Environment.GetCommandLineArgs());

    private static double Factor(string[] args)
    {
        var at = Array.FindIndex(args, a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < args.Length
            && double.TryParse(args[at + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var factor)
            && factor >= 1 && factor <= 3
            ? factor
            : Usual;
    }

    public static void Apply()
    {
        if (!IsOn)
        {
            return;
        }

#if WINDOWS
        static double Size(Microsoft.Maui.Font font) => (font.Size > 0 ? font.Size : 15) * Scale;
        Microsoft.Maui.Handlers.LabelHandler.Mapper.AppendToMapping(nameof(ILabel.Font), (handler, label) => handler.PlatformView.FontSize = Size(label.Font));
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, button) => handler.PlatformView.FontSize = Size(((ITextStyle)button).Font));
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping(nameof(IEntry.Font), (handler, entry) => handler.PlatformView.FontSize = Size(entry.Font));
#endif
    }
}