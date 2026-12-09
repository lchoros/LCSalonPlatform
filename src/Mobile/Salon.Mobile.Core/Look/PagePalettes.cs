namespace Salon.Mobile.Core.Look;

/// <summary>
/// The page's colours in the phone's light and dark settings (ADR 0127). Pure.
/// </summary>
/// <remarks>
/// The light set is the app's look since ADR 0115, unchanged. The web has no dark page yet (ADR 0105 left it for later),
/// so the dark set follows a dark look the owner chose (2026-12-09, a picture of a back office): its structure — a deep
/// page rather than black, cards a step lighter, the things on them a step lighter again (lighter is nearer, as a dark
/// page shows depth), thin low edges, off-white words and grey hints — in the hue of the purple brand at low saturation,
/// as he asked later that day ("on dark theme try to use purple for all"): page <c>#14131D</c>, cards <c>#1C1928</c>,
/// tiles <c>#262336</c>, edges <c>#312D46</c>, words <c>#E8E6ED</c>, hints <c>#A3A0B4</c>. Each is the earlier
/// navy-slate value's luminance at hue 250, so every contrast stays where it was. The red of an error red-400 on red-950.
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
        Surface: "#262336",
        Page: "#14131D",
        CardFill: "#1C1928",
        Line: "#312D46",
        LineStrong: "#756F8E",
        Ink: "#E8E6ED",
        InkSoft: "#D5D4DF",
        MutedInk: "#A3A0B4",
        Faint: "#756F8E",
        Disabled: "#555268",
        WaitingFill: "#332F49",
        WaitingInk: "#A3A0B4",
        CountFill: "#413C5D",
        CountInk: "#D4D3DC",
        PaleInk: "#A3A0B4",
        PaleLine: "#312D46",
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