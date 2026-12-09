namespace Salon.Mobile.Core.Look;

/// <summary>
/// The colours of the page itself, whatever the salon's button colour (ADR 0115, 0127): the page, its cards and fields,
/// the words, the lines, the waiting button, the chips' counts, and the red of an error. "#RRGGBB", under the app's
/// resource keys (<c>Resources/Styles/Colors.xaml</c>). Tailwind's stone, slate, red and emerald, as the web's pages use.
/// </summary>
/// <param name="Name">"light" or "dark".</param>
/// <param name="Surface">Fields, chips, day tiles, times, faces, white cards and the bar at the bottom (white in the light).</param>
/// <param name="Page">Behind everything, and the sheets.</param>
/// <param name="CardFill">The grey cards (the visit, a service on the time page) and the morning/afternoon bar.</param>
/// <param name="Line">Hairlines and the white card's edge.</param>
/// <param name="LineStrong">The edges of fields, chips and times.</param>
/// <param name="Ink">Titles, names and values.</param>
/// <param name="InkSoft">Sentences, a row's name, labels.</param>
/// <param name="MutedInk">Lengths, hints, captions, the search icon.</param>
/// <param name="Faint">A field's placeholder.</param>
/// <param name="Disabled">Kept for a control that cannot be used.</param>
/// <param name="WaitingFill">A button not yet allowed.</param>
/// <param name="WaitingInk">Its words.</param>
/// <param name="CountFill">The count on a chip.</param>
/// <param name="CountInk">Its number, and a subcategory's heading.</param>
/// <param name="PaleInk">A chip with nothing under the search.</param>
/// <param name="PaleLine">Its edge.</param>
/// <param name="Free">The mark of a day with free times.</param>
/// <param name="Danger">An error's words and a wrong field's edge.</param>
/// <param name="DangerSoft">Behind a message at the top.</param>
/// <param name="DangerEdge">Its edge, and a day with no times.</param>
/// <param name="DangerStrike">The line through a day with no times.</param>
public sealed record PagePalette(
    string Name,
    string Surface,
    string Page,
    string CardFill,
    string Line,
    string LineStrong,
    string Ink,
    string InkSoft,
    string MutedInk,
    string Faint,
    string Disabled,
    string WaitingFill,
    string WaitingInk,
    string CountFill,
    string CountInk,
    string PaleInk,
    string PaleLine,
    string Free,
    string Danger,
    string DangerSoft,
    string DangerEdge,
    string DangerStrike)
{
    /// <summary>Each colour under the app's resource key, in the order of <c>Colors.xaml</c>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Resources =>
    [
        new(nameof(Surface), Surface),
        new(nameof(Page), Page),
        new(nameof(CardFill), CardFill),
        new(nameof(Line), Line),
        new(nameof(LineStrong), LineStrong),
        new(nameof(Ink), Ink),
        new(nameof(InkSoft), InkSoft),
        new(nameof(MutedInk), MutedInk),
        new(nameof(Faint), Faint),
        new(nameof(Disabled), Disabled),
        new(nameof(WaitingFill), WaitingFill),
        new(nameof(WaitingInk), WaitingInk),
        new(nameof(CountFill), CountFill),
        new(nameof(CountInk), CountInk),
        new(nameof(PaleInk), PaleInk),
        new(nameof(PaleLine), PaleLine),
        new(nameof(Free), Free),
        new(nameof(Danger), Danger),
        new(nameof(DangerSoft), DangerSoft),
        new(nameof(DangerEdge), DangerEdge),
        new(nameof(DangerStrike), DangerStrike),
    ];
}