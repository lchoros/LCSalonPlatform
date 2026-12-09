using System.Buffers.Binary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;

namespace Salon.Services.Settings;

/// <summary>
/// Reads and writes through the tenant filter, so another salon's photo is simply not there. The log gets ids and sizes
/// only: the file's name is never read. Every change holds the salon's gallery for the rest of the caller's transaction,
/// so two tabs adding, describing, moving or removing at once queue up instead of passing the limit or numbering two photos alike.
/// </summary>
internal sealed class SalonPhotoService(SalonDbContext db, ITenantContext tenantContext, IClock clock, ILogger<SalonPhotoService> logger) : ISalonPhotoService
{
    /// <summary>The first half of the advisory lock's key: "the gallery of a salon"; the second half names the salon.</summary>
    private const int GalleryLockClass = 117;

    public async Task<IReadOnlyList<SalonPhotoEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        var photos = await db.SalonPhotos.AsNoTracking()
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Description, p.UpdatedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. photos.Select(p => new SalonPhotoEntry(p.Id, p.Description, PictureRules.VersionOf(p.UpdatedAt)))];
    }

    public async Task<SalonPhotoFile?> FindAsync(Guid photoId, CancellationToken cancellationToken = default)
    {
        var photo = await db.SalonPhotos.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == photoId, cancellationToken).ConfigureAwait(false);
        return photo is null ? null : new SalonPhotoFile(photo.ContentType, photo.Bytes, PictureRules.VersionOf(photo.UpdatedAt));
    }

    public async Task<SalonPhotoOutcome> AddAsync(ReadOnlyMemory<byte> content, string? description, CancellationToken cancellationToken = default)
    {
        switch (PictureRules.Check(content.Span))
        {
            case PictureProblem.Empty:
                return SalonPhotoOutcome.Empty;
            case PictureProblem.TooLarge:
                return SalonPhotoOutcome.TooLarge;
            case PictureProblem.NotAPicture:
                return SalonPhotoOutcome.NotAPicture;
        }

        var text = SalonPhotoRules.Description(description);
        if (text is null)
        {
            return SalonPhotoOutcome.NoDescription;
        }

        if (!SalonPhotoRules.IsDescription(text))
        {
            return SalonPhotoOutcome.DescriptionTooLong;
        }

        await LockGalleryAsync(cancellationToken).ConfigureAwait(false);
        var count = await db.SalonPhotos.CountAsync(cancellationToken).ConfigureAwait(false);
        if (!SalonPhotoRules.CanAdd(count))
        {
            return SalonPhotoOutcome.Full;
        }

        var contentType = PictureRules.SniffContentType(content.Span)!;
        var photo = new SalonPhoto
        {
            ContentType = contentType,
            Bytes = content.ToArray(),
            Description = text,
            SortOrder = count + 1,
            UpdatedAt = clock.GetCurrentInstant(),
        };
        db.SalonPhotos.Add(photo);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Salon photo {PhotoId} added at place {Place}: {Bytes} bytes of {ContentType}", photo.Id, photo.SortOrder, content.Length, contentType);
        return SalonPhotoOutcome.Saved;
    }

    public async Task<SalonPhotoOutcome> DescribeAsync(Guid photoId, string? description, CancellationToken cancellationToken = default)
    {
        var text = SalonPhotoRules.Description(description);
        if (text is null)
        {
            return SalonPhotoOutcome.NoDescription;
        }

        if (!SalonPhotoRules.IsDescription(text))
        {
            return SalonPhotoOutcome.DescriptionTooLong;
        }

        // Held like every other change, so an edit that meets a removal in another tab waits for it and then finds nothing.
        await LockGalleryAsync(cancellationToken).ConfigureAwait(false);
        var photo = await db.SalonPhotos.FirstOrDefaultAsync(p => p.Id == photoId, cancellationToken).ConfigureAwait(false);
        if (photo is null)
        {
            return SalonPhotoOutcome.NoSuchPhoto;
        }

        // The words only: UpdatedAt versions the picture, and the picture has not changed.
        photo.Description = text;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Salon photo {PhotoId} described in {Characters} characters", photoId, text.Length);
        return SalonPhotoOutcome.Saved;
    }

    public async Task<bool> MoveAsync(Guid photoId, SalonPhotoMove move, CancellationToken cancellationToken = default)
    {
        await LockGalleryAsync(cancellationToken).ConfigureAwait(false);
        var photos = await GalleryAsync(cancellationToken).ConfigureAwait(false);
        var order = SalonPhotoRules.Move([.. photos.Select(p => p.Id)], photoId, move);
        if (order is null)
        {
            return false;
        }

        Renumber(photos, order);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Salon photo {PhotoId} moved {Move}", photoId, move);
        return true;
    }

    public async Task<bool> RemoveAsync(Guid photoId, CancellationToken cancellationToken = default)
    {
        await LockGalleryAsync(cancellationToken).ConfigureAwait(false);
        var photos = await GalleryAsync(cancellationToken).ConfigureAwait(false);
        var photo = photos.FirstOrDefault(p => p.Id == photoId);
        if (photo is null)
        {
            return false;
        }

        // Deleted, not hidden: there is no history of photos.
        db.SalonPhotos.Remove(photo);
        Renumber(photos, [.. photos.Where(p => p.Id != photoId).Select(p => p.Id)]);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Salon photo {PhotoId} removed: {Bytes} bytes deleted", photoId, photo.Bytes.Length);
        return true;
    }

    /// <summary>The salon's photos in their order, tracked. Bytes and all: a salon has at most eight, and only changes read them.</summary>
    private Task<List<SalonPhoto>> GalleryAsync(CancellationToken cancellationToken)
        => db.SalonPhotos.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync(cancellationToken);

    /// <summary>Numbers the photos 1 to n in the given order; only a photo whose place changed is written.</summary>
    private static void Renumber(List<SalonPhoto> photos, IReadOnlyList<Guid> order)
    {
        for (var place = 0; place < order.Count; place++)
        {
            var photo = photos.First(p => p.Id == order[place]);
            if (photo.SortOrder != place + 1)
            {
                photo.SortOrder = place + 1;
            }
        }
    }

    /// <summary>
    /// A transaction-scoped advisory lock on this salon's gallery: no table row stands for "the gallery", and an empty
    /// gallery has no photo row to hold. It is let go when the caller's transaction ends.
    /// </summary>
    private async Task LockGalleryAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("The salon's photos belong to a salon, but no salon is set.");
        var salonKey = LockKeyOf(tenantId);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({GalleryLockClass}, {salonKey})", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Four random bytes of the salon's id: two salons sharing a key only ever wait for each other, nothing worse.</summary>
    private static int LockKeyOf(Guid tenantId)
    {
        Span<byte> bytes = stackalloc byte[16];
        tenantId.TryWriteBytes(bytes);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
    }
}