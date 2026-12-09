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
/// know, or an older server that does not say, is the purple. The app puts <see cref="Palette"/> on its brand resources
/// at start-up and again on <see cref="Changed"/>.
/// </summary>
public sealed class SalonLook
{
    private readonly IColourMemory _memory;

    public SalonLook(BookingSession session, IColourMemory memory)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(memory);
        _memory = memory;
        Palette = BrandPalettes.For(memory.Recall());
        session.SalonChanged += (_, _) => Follow(session.Salon);
    }

    public BrandPalette Palette { get; private set; }

    /// <summary>The palette changed; raised on the thread that set the salon (the screens' own, the UI thread).</summary>
    public event EventHandler? Changed;

    /// <summary>Wears the salon's colour and remembers it for the next start. Nothing changes until a salon has answered.</summary>
    public void Follow(SalonInfo? salon)
    {
        if (salon is null)
        {
            return;
        }

        var palette = BrandPalettes.For(salon.ButtonColour);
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
}