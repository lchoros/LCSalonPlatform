using System.Collections;
using System.Globalization;

namespace Salon.Mobile.Formatting;

// The value converters the pages use, registered once in App.xaml. The Core's screen models give every price, length,
// date and sentence as text already; these only turn a raw state into what a view needs (shown or not, faint or not,
// a name's initials). None of them calls anything or keeps anything.

/// <summary>Base for one-way converters: XAML never writes these values back.</summary>
internal abstract class OneWayConverter : IValueConverter
{
    public abstract object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>A name to its initials ("Anna Nowak" to "AN"), for a circle without a photo.</summary>
internal sealed class InitialsConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var words = (value as string ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Concat(words.Take(2).Select(word => char.ToUpper(word[0], culture)));
    }
}

/// <summary>True when the value is there: not null, not an empty text, not an empty list. Parameter <c>not</c> turns it round.</summary>
internal sealed class HasValueConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Has(value) != (parameter as string == "not");
    }

    private static bool Has(object? value)
    {
        return value switch
        {
            null => false,
            string text => !string.IsNullOrWhiteSpace(text),
            ICollection list => list.Count > 0,
            IEnumerable sequence => sequence.Cast<object?>().Any(),
            _ => true,
        };
    }
}

/// <summary>A list holds more than one item (a visit of several services, whose cards can be taken out).</summary>
internal sealed class SeveralConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is ICollection { Count: > 1 };
    }
}

/// <summary>Not.</summary>
internal sealed class InvertConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is not true;
    }
}

/// <summary>Pale until allowed: true is fully drawn, false is faint (still tappable, ADR 0096).</summary>
internal sealed class AllowedOpacityConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? 1d : 0.6d;
    }
}

/// <summary>
/// A picture's address to what an Image loads, with MAUI's own loading (no package, ADR 0119): an address on the
/// salon's host is fetched in the background and cached; a <c>data:</c> address (the demo salon's pictures, drawn in
/// code) is read from its own bytes. Anything else is no picture, and the letter under it stays in view.
/// </summary>
internal sealed class PictureSourceConverter : OneWayConverter
{
    public override object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Uri { IsAbsoluteUri: true } address)
        {
            return null;
        }

        if (string.Equals(address.Scheme, "data", StringComparison.OrdinalIgnoreCase))
        {
            var text = address.OriginalString;
            var comma = text.IndexOf(',', StringComparison.Ordinal);
            if (comma < 0 || !text[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            try
            {
                var bytes = System.Convert.FromBase64String(text[(comma + 1)..]);
                return ImageSource.FromStream(() => new MemoryStream(bytes));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        return address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp ? ImageSource.FromUri(address) : null;
    }
}