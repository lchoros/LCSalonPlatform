using Salon.Core.Pictures;
using Salon.Core.Settings;

namespace Salon.Services.Settings;

/// <summary>
/// The photos of the salon on its "About us" page (ADR 0117), kept the way staff faces and service pictures are
/// (ADR 0088, ADR 0100). A service, not a slice, because the owner's form, the address a browser fetches and the
/// public page all need it and none may reference another.
/// </summary>
public interface ISalonPhotoService
{
    /// <summary>The gallery in its order: ids, descriptions and versions, never the bytes.</summary>
    Task<IReadOnlyList<SalonPhotoEntry>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>The photo itself; null when this salon has none with that id.</summary>
    Task<SalonPhotoFile?> FindAsync(Guid photoId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the photo at the end of the gallery. The content is judged by its bytes (<see cref="PictureRules.Check"/>),
    /// the description by <see cref="SalonPhotoRules.IsDescription"/>, and a full gallery takes no more; nothing is
    /// stored unless the outcome is <see cref="SalonPhotoOutcome.Saved"/>. Call it inside a transaction (a command):
    /// it holds the salon's gallery so two uploads queue up.
    /// </summary>
    Task<SalonPhotoOutcome> AddAsync(ReadOnlyMemory<byte> content, string? description, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes what the photo is said to show, by the same rule as on adding (<see cref="SalonPhotoRules.IsDescription"/>).
    /// Only the words change: the bytes, the place and the version stay, so the address a browser keeps still holds.
    /// <see cref="SalonPhotoOutcome.NoSuchPhoto"/> when the salon has no such photo. Call it inside a transaction.
    /// </summary>
    Task<SalonPhotoOutcome> DescribeAsync(Guid photoId, string? description, CancellationToken cancellationToken = default);

    /// <summary>Moves the photo one place. False when the salon has no such photo; true also at either end, where it stays.</summary>
    Task<bool> MoveAsync(Guid photoId, SalonPhotoMove move, CancellationToken cancellationToken = default);

    /// <summary>Deletes the photo, bytes and all, and closes the gap. False when the salon has no such photo.</summary>
    Task<bool> RemoveAsync(Guid photoId, CancellationToken cancellationToken = default);
}

/// <param name="Description">The alt text of the photo.</param>
/// <param name="Version">Changes with every new photo; the address a browser may keep for good carries it.</param>
public sealed record SalonPhotoEntry(Guid Id, string Description, string Version);

public sealed record SalonPhotoFile(string ContentType, ReadOnlyMemory<byte> Content, string Version);

public enum SalonPhotoOutcome
{
    Saved,

    /// <summary>No file, or one with nothing in it.</summary>
    Empty,

    /// <summary>More than <see cref="PictureRules.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>Not a JPEG, PNG or WebP picture.</summary>
    NotAPicture,

    /// <summary>No description, or only spaces.</summary>
    NoDescription,

    /// <summary>A description longer than <see cref="SalonPhotoRules.DescriptionMaxLength"/>.</summary>
    DescriptionTooLong,

    /// <summary>The gallery already has <see cref="SalonPhotoRules.MaxPhotos"/> photos.</summary>
    Full,

    /// <summary>The salon has no photo with that id (another salon's id included).</summary>
    NoSuchPhoto,
}