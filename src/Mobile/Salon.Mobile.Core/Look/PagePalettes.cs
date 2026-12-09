namespace Salon.Mobile.Core.Look;

/// <summary>
/// The page's colours in the phone's light and dark settings (ADR 0127). Pure.
/// </summary>
/// <remarks>
/// The light set is the app's look since ADR 0115, unchanged. The web has no dark page yet (ADR 0105 left it for later),
/// so the dark set follows a dark look the owner chose (2026-12-09, a picture of a back office; colours sampled from it):
/// a deep navy-slate page <c>#0D1420</c> rather than black, grey cards <c>#131B2A</c>, the things on them a step lighter
/// (lighter is nearer, as a dark page shows depth), thin low edges <c>#243049</c>; words off-white with a cool cast
/// (Tailwind gray-200 and -300) and slate-400 for hints; field edges slate-500; the red of an error red-400 on red-950.
/// One page for every salon colour. Every pair a page draws is checked in
/// <c>tests/Salon.Tests.Mobile/Look/DarkContrastTests.cs</c>.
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
        Surface: "#1B2537",
        Page: "#0D1420",
        CardFill: "#131B2A",
        Line: "#243049",
        LineStrong: "#64748B",
        Ink: "#E5E7EB",
        InkSoft: "#D1D5DB",
        MutedInk: "#94A3B8",
        Faint: "#64748B",
        Disabled: "#475569",
        WaitingFill: "#263247",
        WaitingInk: "#94A3B8",
        CountFill: "#334155",
        CountInk: "#CBD5E1",
        PaleInk: "#94A3B8",
        PaleLine: "#243049",
        Free: "#10B981",
        Danger: "#F87171",
        DangerSoft: "#450A0A",
        DangerEdge: "#DC2626",
        DangerStrike: "#EF4444");

    public static PagePalette For(PhoneTheme theme)
    {
        return theme == PhoneTheme.Dark ? Dark : Light;
    }
}