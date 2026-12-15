namespace Salon.Services.Notifications;

/// <summary>
/// The salon's logo at the top of an email (ADR 0132, follow-up). A mail program fetches it from the salon's own host,
/// so the address must be absolute and on the web; anything else is refused rather than written into the message.
/// </summary>
/// <param name="Url">The absolute http(s) address of the logo.</param>
/// <param name="Alt">The salon's name: what a reader sees while pictures are off.</param>
/// <param name="Width">The box's width in CSS pixels.</param>
/// <param name="Height">The box's height in CSS pixels.</param>
public sealed record EmailLogo
{
    public EmailLogo(string url, string alt, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(alt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("A logo in an email needs an absolute web address.", nameof(url));
        }

        Url = url;
        Alt = alt;
        Width = width;
        Height = height;
    }

    public string Url { get; }

    public string Alt { get; }

    public int Width { get; }

    public int Height { get; }
}