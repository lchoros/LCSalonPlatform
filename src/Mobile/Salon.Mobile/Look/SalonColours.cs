using Salon.Mobile.Core.Look;

namespace Salon.Mobile.Look;

/// <summary>
/// Puts the salon's button colour on the app (ADR 0122): the shades of <see cref="SalonLook.Palette"/> replace the brand
/// keys of <c>Resources/Styles/Colors.xaml</c> in the application's own resources, at start-up and whenever the salon's
/// answer changes the colour. Every page and style names those keys as <c>{DynamicResource ...}</c>, so pages already
/// built follow at once. Done on the UI thread.
/// </summary>
internal static class SalonColours
{
    public static void Wear(Application app, SalonLook look)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(look);
        Put(app.Resources, look.Palette);
        look.Changed += (_, _) =>
        {
            var palette = look.Palette;
            if (app.Dispatcher.IsDispatchRequired)
            {
                app.Dispatcher.Dispatch(() => Put(app.Resources, palette));
                return;
            }

            Put(app.Resources, palette);
        };
    }

    private static void Put(ResourceDictionary resources, BrandPalette palette)
    {
        foreach (var (key, hex) in palette.Resources)
        {
            resources[key] = Color.FromArgb(hex);
        }
    }
}