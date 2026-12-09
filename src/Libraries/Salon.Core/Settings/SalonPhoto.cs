using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Pictures;
using Salon.Core.Tenancy;

namespace Salon.Core.Settings;

/// <summary>
/// A photo of the salon on its "About us" page (ADR 0117): the room, the chairs, the front door. Kept in the database
/// like a staff or a service picture (ADR 0088, ADR 0100) because the pilot host's deploy sync deletes files it did not
/// ship. Tenant-owned, in its own table so the list a page shows never drags the bytes along. Not personal data of a
/// client: it belongs to the salon.
/// </summary>
public class SalonPhoto : BaseEntity, ITenantEntity
{
    public const int ContentTypeMaxLength = PictureRules.ContentTypeMaxLength;

    public Guid TenantId { get; set; }

    /// <summary>What the bytes were found to be (<see cref="PictureRules.SniffContentType"/>), never what the browser claimed.</summary>
    public required string ContentType { get; set; }

    /// <summary>The photo exactly as uploaded: nothing resizes or re-encodes it.</summary>
    public required byte[] Bytes { get; set; }

    /// <summary>What the photo shows, in a few words (<see cref="SalonPhotoRules.Description"/>): its alt text.</summary>
    public required string Description { get; set; }

    /// <summary>Where it stands in the gallery: 1 is first. The salon's photos are numbered 1 to n without gaps.</summary>
    public int SortOrder { get; set; }

    /// <summary>When this photo was put in place; the address of the photo is versioned by it.</summary>
    public Instant UpdatedAt { get; set; }
}
