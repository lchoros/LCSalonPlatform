using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Booking;

namespace Salon.Mobile.Core.Look;

/// <summary>Where the app keeps the last salon colour it wore between starts (MAUI's Preferences in the app).</summary>
public interface IColourMemory
{
    /// <summary>The name remembered, or null on a first start.</summary>
    string? Recall();

    void Remember(string name);
}

/// <summary>A memory that lasts as long as the app: what a picture run and the tests use, so no run leaves a colour behind.</summary>
public sealed class ColourMemoryForThisRun : IColourMemory
{
    private string? _name;

    public string? Recall() => _name;

    public void Remember(string name) => _name = name;
}

/// <summary>
/// The colour the app wears (ADR 0122): the salon's own button colour (<see cref="SalonInfo.ButtonColour"/>), as its web
/// pages wear it. Before the salon has answered, the colour remembered from the last start, else the purple; once it
/// answers, its colour, remembered for the next start, and again whenever its answer changes. A colour the app does not
/// know, or an older server that does not say, is the purple. It follows the phone's light or dark setting too
/// (<see cref="FollowPhone"/>, ADR 0127): the page's colours and the salon's colour in its shades for that setting. The
/// app puts <see cref="Resources"/> on its own at start-up and again on <see cref="Changed"/>.
/// </summary>
public sealed class SalonLook
{
    private readonly IColourMemory _memory;

    public SalonLook(BookingSession session, IColourMemory memory)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(memory);
        _memory = memory;
        Palette = BrandPalettes.For(memory.Recall(), Theme);
        session.SalonChanged += (_, _) => Follow(session.Salon);
    }

    /// <summary>The salon's colour in the shades of <see cref="Theme"/>.</summary>
    public BrandPalette Palette { get; private set; }

    /// <summary>The phone's setting being followed; light until the app says otherwise.</summary>
    public PhoneTheme Theme { get; private set; } = PhoneTheme.Light;

    /// <summary>The page's own colours for <see cref="Theme"/>.</summary>
    public PagePalette Page => PagePalettes.For(Theme);

    /// <summary>The salon's colour where it fills a shape, for <see cref="Theme"/>.</summary>
    public BrandFills Fills => BrandFills.For(Palette, Theme);

    /// <summary>Every colour the app wears, under its resource key: the page's, then the salon's shades, then its fills.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Resources => [.. Page.Resources, .. Palette.Resources, .. Fills.Resources];

    /// <summary>The colours changed; raised on the thread that set the salon or the setting (the UI thread).</summary>
    public event EventHandler? Changed;

    /// <summary>Wears the salon's colour and remembers it for the next start. Nothing changes until a salon has answered.</summary>
    public void Follow(SalonInfo? salon)
    {
        if (salon is null)
        {
            return;
        }

        var palette = BrandPalettes.For(salon.ButtonColour, Theme);
        if (!string.Equals(_memory.Recall(), palette.Name, StringComparison.Ordinal))
        {
            _memory.Remember(palette.Name);
        }

        if (palette == Palette)
        {
            return;
        }

        Palette = palette;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The phone switched to light or dark (or the app started): the same salon colour in that setting's shades.</summary>
    public void FollowPhone(PhoneTheme theme)
    {
        if (theme == Theme)
        {
            return;
        }

        Theme = theme;
        Palette = BrandPalettes.For(Palette.Name, theme);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}