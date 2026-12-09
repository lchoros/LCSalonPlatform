using System.Globalization;
using NodaTime;

namespace Salon.Core.Pictures;

/// <summary>Why a file is not taken as a picture.</summary>
public enum PictureProblem
{
    /// <summary>No file, or a file with nothing in it.</summary>
    Empty,

    /// <summary>More than <see cref="PictureRules.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>The bytes are not a JPEG, a PNG or a WebP picture, whatever the file is called.</summary>
    NotAPicture,
}

/// <summary>What a picture is for; it decides how large a browser makes a big photo before sending it (ADR 0121).</summary>
public enum PictureUse
{
    /// <summary>A staff member's face, shown in a small circle.</summary>
    Face,

    /// <summary>The picture of a service, shown in a circle and in the service's sheet.</summary>
    Service,

    /// <summary>A photo of the salon on "About us", which a client may open whole.</summary>
    Gallery,

    /// <summary>The salon's own logo at the top of its pages (ADR 0132), which keeps its see-through parts.</summary>
    Logo,
}

/// <summary>
/// What counts as a picture a salon may upload (ADR 0088, ADR 0100): a JPEG, PNG or WebP of at most 512 KB, told by
/// the first bytes of the file and never by its name or by what the browser says it is. The face of a staff member
/// and the picture of a service follow the same rule; neither is resized or re-encoded, so the cap is what keeps the
/// booking page light. A browser with script makes a larger photo smaller before sending it (ADR 0121); the server
/// still judges whatever arrives by this rule.
/// </summary>
public static class PictureRules
{
    /// <summary>Stored as uploaded and sent to every visitor of the booking page, so it has to stay small.</summary>
    public const int MaxBytes = MaxKilobytes * 1024;

    /// <summary>The cap as shown in messages.</summary>
    public const int MaxKilobytes = 512;

    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string WebP = "image/webp";

    /// <summary>The longest content type a picture can be found to be; the column that keeps it is this long.</summary>
    public const int ContentTypeMaxLength = 20;

    /// <summary>The types a file may be found to be; the list a file picker is given.</summary>
    public static IReadOnlyList<string> ContentTypes { get; } = [Jpeg, Png, WebP];

    /// <summary>The longest side, in pixels, a browser gives a face it makes smaller: about three times its largest circle and room to spare.</summary>
    public const int FaceLongestSide = 640;

    /// <summary>The longest side of a service picture made smaller: three times the 240 pixels of the service's sheet, rounded up.</summary>
    public const int ServiceLongestSide = 960;

    /// <summary>The longest side of a salon photo made smaller: it may be opened whole on a phone or a laptop.</summary>
    public const int GalleryLongestSide = 1600;

    /// <summary>
    /// The longest side of a logo made smaller: the header shows it at most 240 CSS pixels wide (ADR 0132), and two and a
    /// half times that keeps it sharp on a phone's screen.
    /// </summary>
    public const int LogoLongestSide = 600;

    /// <summary>
    /// The longest side a browser scales a photo down to before sending it, when the photo is over <see cref="MaxBytes"/>
    /// (ADR 0121). A picture already under the cap is sent as chosen, whatever its size in pixels.
    /// </summary>
    public static int LongestSide(PictureUse use) => use switch
    {
        PictureUse.Face => FaceLongestSide,
        PictureUse.Service => ServiceLongestSide,
        PictureUse.Gallery => GalleryLongestSide,
        PictureUse.Logo => LogoLongestSide,
        _ => throw new ArgumentOutOfRangeException(nameof(use), use, "Not a use of a picture."),
    };

    /// <summary>The content type the first bytes say the file is, or null when it is none of the three.</summary>
    public static string? SniffContentType(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith(JpegSignature))
        {
            return Jpeg;
        }

        if (content.StartsWith(PngSignature))
        {
            return Png;
        }

        // RIFF is a container for sound and video too: a WebP says so in bytes 8 to 11, after the four of its length.
        if (content.Length >= WebPMarkOffset + WebPMark.Length && content.StartsWith(RiffSignature) && content[WebPMarkOffset..].StartsWith(WebPMark))
        {
            return WebP;
        }

        return null;
    }

    /// <summary>Why the file is refused, or null when it may be stored. Size is judged first: a file too large is not read further.</summary>
    public static PictureProblem? Check(ReadOnlySpan<byte> content)
    {
        if (content.IsEmpty)
        {
            return PictureProblem.Empty;
        }

        if (content.Length > MaxBytes)
        {
            return PictureProblem.TooLarge;
        }

        return SniffContentType(content) is null ? PictureProblem.NotAPicture : null;
    }

    /// <summary>
    /// The version an address of the picture carries: it changes with every new picture, so a browser may keep what
    /// it fetched under one version for good.
    /// </summary>
    public static string VersionOf(Instant updatedAt) => updatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The time a replacing picture is stamped with: now, but strictly later than the picture it replaces whatever the
    /// clock says, so an address a browser already holds is never reused.
    /// </summary>
    public static Instant NextStamp(Instant now, Instant? replaced)
        => replaced is { } previous ? Instant.Max(now, previous + Duration.FromMilliseconds(1)) : now;

    private const int WebPMarkOffset = 8;

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> RiffSignature => "RIFF"u8;

    private static ReadOnlySpan<byte> WebPMark => "WEBP"u8;
}