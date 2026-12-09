using Salon.Core.Pictures;
using Salon.Core.Settings;

namespace Salon.Services.Settings;

/// <summary>
/// The salon's own logo (ADR 0132), kept the way its photos are (ADR 0117). A service, not a slice, because the owner's
/// form, the address a browser fetches and the header of every public page all need it and none may reference another.
/// </summary>
public interface ISalonLogoService
{
    /// <summary>
    /// The logo's id, version and size, never the bytes; null when the salon has none. Read once per scope and salon (a
    /// request asks from several places), and afresh after <see cref="SetAsync"/> or <see cref="RemoveAsync"/>.
    /// </summary>
    Task<SalonLogoEntry?> CurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>The logo itself; null when this salon has none with that id.</summary>
    Task<SalonLogoFile?> FindAsync(Guid logoId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the logo in place, replacing the one there was. The content is judged by its bytes
    /// (<see cref="PictureRules.Check"/>) and must say its size (<see cref="PictureSize.Read"/>); nothing is stored unless
    /// the outcome is <see cref="SalonLogoOutcome.Saved"/>. Call it inside a transaction (a command): it holds the
    /// salon's logo so two uploads queue up.
    /// </summary>
    Task<SalonLogoOutcome> SetAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);

    /// <summary>Deletes the logo, bytes and all. False when the salon had none.</summary>
    Task<bool> RemoveAsync(CancellationToken cancellationToken = default);
}

/// <param name="Version">Changes with every new logo; the address a browser may keep for good carries it.</param>
/// <param name="Size">The logo's own width and height in pixels; <see cref="SalonLogoRules.Box"/> turns it into its box.</param>
public sealed record SalonLogoEntry(Guid Id, string Version, PictureSize Size);

public sealed record SalonLogoFile(string ContentType, ReadOnlyMemory<byte> Content, string Version);

public enum SalonLogoOutcome
{
    Saved,

    /// <summary>No file, or one with nothing in it.</summary>
    Empty,

    /// <summary>More than <see cref="PictureRules.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>Not a JPEG, PNG or WebP picture whose size can be read (an SVG included).</summary>
    NotAPicture,
}