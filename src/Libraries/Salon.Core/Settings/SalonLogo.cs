using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Pictures;
using Salon.Core.Tenancy;

namespace Salon.Core.Settings;

/// <summary>
/// The salon's own logo (ADR 0132), shown at the top of its public pages in place of its name. One per salon: a new one
/// replaces it. Kept in the database like the salon's photos (ADR 0117) because the pilot host's deploy sync deletes
/// files it did not ship; tenant-owned, in its own table so the header asks for a few small columns, never the bytes.
/// </summary>
public class SalonLogo : BaseEntity, ITenantEntity
{
    public const int ContentTypeMaxLength = PictureRules.ContentTypeMaxLength;

    public Guid TenantId { get; set; }

    /// <summary>What the bytes were found to be (<see cref="PictureRules.SniffContentType"/>), never what the browser claimed.</summary>
    public required string ContentType { get; set; }

    /// <summary>The logo exactly as uploaded: nothing re-encodes it, so a clear background stays clear.</summary>
    public required byte[] Bytes { get; set; }

    /// <summary>Its width in pixels, as its bytes say (<see cref="PictureSize.Read"/>); with the height, the shape of its box.</summary>
    public int Width { get; set; }

    /// <summary>Its height in pixels, as its bytes say.</summary>
    public int Height { get; set; }

    /// <summary>When this logo was put in place; its address is versioned by it, so a new logo has a new address.</summary>
    public Instant UpdatedAt { get; set; }
}