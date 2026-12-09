using Salon.Mobile.Core.Look;

namespace Salon.Mobile.Look;

/// <summary>
/// The last salon colour worn, kept in MAUI's own <see cref="Preferences"/> (ADR 0122), so a later start wears it before
/// the salon has answered instead of flashing the purple. Only the colour's name is kept, nothing about the client.
/// </summary>
internal sealed class PreferencesColourMemory : IColourMemory
{
    private const string Key = "salon.buttonColour";

    public string? Recall()
    {
        try
        {
            return Preferences.Default.Get<string?>(Key, null);
        }
        catch (Exception)
        {
            // A colour that cannot be read is the purple; it must never stop a booking.
            return null;
        }
    }

    public void Remember(string name)
    {
        try
        {
            Preferences.Default.Set(Key, name);
        }
        catch (Exception)
        {
            // Not remembered: the next start wears the purple until the salon answers, as a first start does.
        }
    }
}