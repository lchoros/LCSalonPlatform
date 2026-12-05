using NodaTime;
using Salon.Core.Domain;
using Salon.Core.Pictures;
using Salon.Core.Tenancy;

namespace Salon.Core.Catalog;

/// <summary>
/// The picture of a service (ADR 0100), the "miniature" a client sees beside its name on the booking page: one per
/// service, kept in the database for the reason a staff photo is (ADR 0088: the pilot host's deploy sync deletes files
/// it did not ship). Tenant-owned, in its own table so a list of services never drags the bytes along. It goes with
/// the service.
/// </summary>
public class ServicePhoto : BaseEntity, ITenantEntity
{
    public const int ContentTypeMaxLength = PictureRules.ContentTypeMaxLength;

    public Guid TenantId { get; set; }

    /// <summary>The service in the picture; one picture each.</summary>
    public Guid ServiceId { get; set; }

    /// <summary>What the bytes were found to be (<see cref="PictureRules.SniffContentType"/>), never what the browser claimed.</summary>
    public required string ContentType { get; set; }

    /// <summary>The picture exactly as uploaded: nothing resizes or re-encodes it.</summary>
    public required byte[] Bytes { get; set; }

    /// <summary>When this picture was put in place; a newer picture has a later one, which is what addresses are versioned by.</summary>
    public Instant UpdatedAt { get; set; }
}