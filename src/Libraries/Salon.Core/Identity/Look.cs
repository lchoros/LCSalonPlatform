namespace Salon.Core.Identity;

/// <summary>
/// How the back office looks to one signed-in person (ADR 0128): their own choice, kept on their login, so it follows
/// them to every device they sign in on and changes nothing for anybody else. The salon's public pages are always
/// light, whatever is chosen here.
/// </summary>
public enum Look
{
    /// <summary>The look every page had before the choice existed; the default.</summary>
    Light = 0,

    Dark = 1,

    /// <summary>Light or dark as the device itself is set, decided by the stylesheet alone (no script).</summary>
    SameAsDevice = 2,
}

/// <summary>The words a form posts for a <see cref="Look"/> and the value the page wears on <c>&lt;html data-theme&gt;</c>.</summary>
public static class Looks
{
    public const string LightValue = "light";
    public const string DarkValue = "dark";
    public const string SameAsDeviceValue = "device";

    /// <summary>Every look on offer, in the order the page lists them.</summary>
    public static IReadOnlyList<Look> All { get; } = [Look.Light, Look.Dark, Look.SameAsDevice];

    /// <summary>The form's word for <paramref name="look"/>.</summary>
    public static string ToValue(Look look) => look switch
    {
        Look.Dark => DarkValue,
        Look.SameAsDevice => SameAsDeviceValue,
        _ => LightValue,
    };

    /// <summary>The look a posted word names; false for anything that is not exactly one of the three words.</summary>
    public static bool TryParse(string? value, out Look look)
    {
        switch (value)
        {
            case LightValue:
                look = Look.Light;
                return true;
            case DarkValue:
                look = Look.Dark;
                return true;
            case SameAsDeviceValue:
                look = Look.SameAsDevice;
                return true;
            default:
                look = Look.Light;
                return false;
        }
    }

    /// <summary>
    /// The value of <c>data-theme</c> on <c>&lt;html&gt;</c>, or null for the light look, which carries no attribute at
    /// all so its markup is byte for byte what it was before the choice existed.
    /// </summary>
    public static string? ThemeAttribute(Look look) => look switch
    {
        Look.Dark => DarkValue,
        Look.SameAsDevice => SameAsDeviceValue,
        _ => null,
    };
}