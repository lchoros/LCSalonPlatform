namespace Salon.Mobile.Core.Look;

/// <summary>
/// The page's colours in the phone's light and dark settings (ADR 0127). Pure.
/// </summary>
/// <remarks>
/// The light set is the app's look since ADR 0115, unchanged. The web has no dark page yet (ADR 0105 left it for later),
/// so the dark set is built from the same Tailwind scales the web's pages use, a step from the other end: the page
/// stone-950, the grey cards stone-900 and the white things stone-800 (lighter is nearer, as a dark page shows depth);
/// words slate-100, -200 and -400; edges slate-500 and -700; the red of an error red-400 on red-950. Every pair a page
/// draws is checked in <c>tests/Salon.Tests.Mobile/Look/DarkContrastTests.cs</c>.
/// </remarks>
public static class PagePalettes
{
    public static PagePalette Light { get; } = new(
        "light",
        Surface: "#FFFFFF",
        Page: "#FAFAF9",
        CardFill: "#F1F5F9",
        Line: "#E2E8F0",
        LineStrong: "#CBD5E1",
        Ink: "#1E293B",
        InkSoft: "#334155",
        MutedInk: "#64748B",
        Faint: "#94A3B8",
        Disabled: "#CBD5E1",
        WaitingFill: "#E2E8F0",
        WaitingInk: "#64748B",
        CountFill: "#F5F5F4",
        CountInk: "#57534E",
        PaleInk: "#78716C",
        PaleLine: "#E7E5E4",
        Free: "#10B981",
        Danger: "#B91C1C",
        DangerSoft: "#FEF2F2",
        DangerEdge: "#FCA5A5",
        DangerStrike: "#EF4444");

    public static PagePalette Dark { get; } = new(
        "dark",
        Surface: "#292524",
        Page: "#0C0A09",
        CardFill: "#1C1917",
        Line: "#334155",
        LineStrong: "#64748B",
        Ink: "#F1F5F9",
        InkSoft: "#E2E8F0",
        MutedInk: "#94A3B8",
        Faint: "#64748B",
        Disabled: "#475569",
        WaitingFill: "#1E293B",
        WaitingInk: "#94A3B8",
        CountFill: "#44403C",
        CountInk: "#D6D3D1",
        PaleInk: "#A8A29E",
        PaleLine: "#44403C",
        Free: "#10B981",
        Danger: "#F87171",
        DangerSoft: "#450A0A",
        DangerEdge: "#B91C1C",
        DangerStrike: "#EF4444");

    public static PagePalette For(PhoneTheme theme)
    {
        return theme == PhoneTheme.Dark ? Dark : Light;
    }
}