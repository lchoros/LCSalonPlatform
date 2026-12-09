namespace Salon.Mobile.Core.Look;

/// <summary>
/// The shades of one button colour (ADR 0105, 0122), as "#RRGGBB", by the names the web gives them
/// (<c>--color-brand-*</c> in the web's <c>Styles/app.css</c>) and the app's resource keys (<c>Resources/Styles/Colors.xaml</c>).
/// </summary>
/// <param name="Name">The colour's name, as <c>SalonInfo.ButtonColour</c> sends it ("sage").</param>
/// <param name="Brand">Buttons, chosen chips, the chosen day and time, links, rings.</param>
/// <param name="BrandStrong">A button pressed or busy.</param>
/// <param name="BrandBright">Progress and smaller marks.</param>
/// <param name="BrandDeep">Words on the <paramref name="BrandSoft"/> wash (a chosen chip's name).</param>
/// <param name="BrandLine">Warmed edges (the "Book" tag, the options' chevron).</param>
/// <param name="BrandEdge">Resting edges (outlined buttons, day tiles).</param>
/// <param name="BrandSoft">Filled chips and circles (a chosen chip, the letter's circle, the tick's circle).</param>
/// <param name="BrandMist">The wash behind a row's opened options.</param>
/// <param name="BrandPale">Words as pale as they go on the page and still read.</param>
/// <param name="OnBrand">Words and marks on a filled button or a chosen day, time or face (white in every colour on offer,
/// on the colour itself; slate-50 on the dark page, on its <see cref="BrandFills"/>, ADR 0127).</param>
public sealed record BrandPalette(
    string Name,
    string Brand,
    string BrandStrong,
    string BrandBright,
    string BrandDeep,
    string BrandLine,
    string BrandEdge,
    string BrandSoft,
    string BrandMist,
    string BrandPale,
    string OnBrand)
{
    /// <summary>Each shade under the app's resource key, in the order of <c>Colors.xaml</c>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Resources =>
    [
        new(nameof(Brand), Brand),
        new(nameof(BrandStrong), BrandStrong),
        new(nameof(BrandBright), BrandBright),
        new(nameof(BrandDeep), BrandDeep),
        new(nameof(BrandLine), BrandLine),
        new(nameof(BrandEdge), BrandEdge),
        new(nameof(BrandSoft), BrandSoft),
        new(nameof(BrandMist), BrandMist),
        new(nameof(BrandPale), BrandPale),
        new(nameof(OnBrand), OnBrand),
    ];
}