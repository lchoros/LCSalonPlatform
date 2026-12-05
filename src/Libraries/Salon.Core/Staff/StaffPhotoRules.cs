using NodaTime;
using Salon.Core.Pictures;

namespace Salon.Core.Staff;

/// <summary>Why a file is not taken as a staff photo.</summary>
public enum StaffPhotoProblem
{
    /// <summary>No file, or a file with nothing in it.</summary>
    Empty,

    /// <summary>More than <see cref="StaffPhotoRules.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>The bytes are not a JPEG, a PNG or a WebP picture, whatever the file is called.</summary>
    NotAPicture,
}

/// <summary>
/// What counts as a staff photo (ADR 0088): a JPEG, PNG or WebP picture of at most 512 KB, told by the first bytes of
/// the file and never by its name or by what the browser says it is. The rule itself is <see cref="PictureRules"/>,
/// which the picture of a service follows too (ADR 0100); this is its name on the staff side.
/// </summary>
public static class StaffPhotoRules
{
    /// <summary>Stored as uploaded and sent to every visitor of the booking page, so it has to stay small.</summary>
    public const int MaxBytes = PictureRules.MaxBytes;

    /// <summary>The cap as shown in messages.</summary>
    public const int MaxKilobytes = PictureRules.MaxKilobytes;

    public const string Jpeg = PictureRules.Jpeg;
    public const string Png = PictureRules.Png;
    public const string WebP = PictureRules.WebP;

    /// <summary>The types a file may be found to be; the list a file picker is given.</summary>
    public static IReadOnlyList<string> ContentTypes => PictureRules.ContentTypes;

    /// <summary>The content type the first bytes say the file is, or null when it is none of the three.</summary>
    public static string? SniffContentType(ReadOnlySpan<byte> content) => PictureRules.SniffContentType(content);

    /// <summary>Why the file is refused, or null when it may be stored. Size is judged first: a file too large is not read further.</summary>
    public static StaffPhotoProblem? Check(ReadOnlySpan<byte> content) => PictureRules.Check(content) switch
    {
        PictureProblem.Empty => StaffPhotoProblem.Empty,
        PictureProblem.TooLarge => StaffPhotoProblem.TooLarge,
        PictureProblem.NotAPicture => StaffPhotoProblem.NotAPicture,
        _ => null,
    };

    /// <summary>
    /// The version an address of the picture carries: it changes with every new picture, so a browser may keep what
    /// it fetched under one version for good.
    /// </summary>
    public static string VersionOf(Instant updatedAt) => PictureRules.VersionOf(updatedAt);
}