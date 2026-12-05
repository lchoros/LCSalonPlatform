using Salon.Core.Pictures;

namespace Salon.Services.Catalog;

/// <summary>
/// The pictures of the salon's services (ADR 0100), kept the way the faces of its staff are (ADR 0088). A service, not
/// a slice, because the upload form, the address a browser fetches, the admin list of services and the public list
/// all need it and none may reference another.
/// </summary>
public interface IServicePhotoService
{
    /// <summary>
    /// Which services have a picture, and the version of each (see <see cref="PictureRules.VersionOf"/>). What a list
    /// asks: two small columns, never the bytes.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> VersionsAsync(CancellationToken cancellationToken = default);

    /// <summary>The version of one service's picture, or null when it has none (or the salon has no such service).</summary>
    Task<string?> VersionAsync(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>The picture itself with whether the service is active; null when there is none in this salon.</summary>
    Task<ServicePhotoFile?> FindAsync(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the picture in place of whatever the service had. The content is judged by its bytes
    /// (<see cref="PictureRules.Check"/>); nothing is stored unless the outcome is <see cref="ServicePhotoOutcome.Saved"/>.
    /// Call it inside a transaction (a command): it holds the service's row so two uploads queue up.
    /// </summary>
    Task<ServicePhotoOutcome> SetAsync(Guid serviceId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);

    /// <summary>Deletes the service's picture. False when the salon has no such service; true also when it had none.</summary>
    Task<bool> RemoveAsync(Guid serviceId, CancellationToken cancellationToken = default);
}

/// <param name="Version">Changes with every new picture; the address a browser may keep for good carries it.</param>
/// <param name="ServiceIsActive">False for a service the salon no longer offers: its picture is not for visitors.</param>
public sealed record ServicePhotoFile(string ContentType, ReadOnlyMemory<byte> Content, string Version, bool ServiceIsActive);

public enum ServicePhotoOutcome
{
    Saved,

    /// <summary>The salon has no such service.</summary>
    NoSuchService,

    /// <summary>No file, or one with nothing in it.</summary>
    Empty,

    /// <summary>More than <see cref="PictureRules.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>Not a JPEG, PNG or WebP picture.</summary>
    NotAPicture,
}