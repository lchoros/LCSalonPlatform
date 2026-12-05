using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Pictures;
using Salon.Data;

namespace Salon.Services.Catalog;

/// <summary>
/// Reads and writes through the tenant filter, so another salon's service is simply not there. The log gets ids and
/// sizes only: the file's name is never read, let alone written down.
/// </summary>
internal sealed class ServicePhotoService(SalonDbContext db, IClock clock, ILogger<ServicePhotoService> logger) : IServicePhotoService
{
    public async Task<IReadOnlyDictionary<Guid, string>> VersionsAsync(CancellationToken cancellationToken = default)
    {
        var stamps = await db.ServicePhotos.AsNoTracking()
            .Select(p => new { p.ServiceId, p.UpdatedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return stamps.ToDictionary(p => p.ServiceId, p => PictureRules.VersionOf(p.UpdatedAt));
    }

    public async Task<string?> VersionAsync(Guid serviceId, CancellationToken cancellationToken = default)
    {
        var stamp = await db.ServicePhotos.AsNoTracking()
            .Where(p => p.ServiceId == serviceId)
            .Select(p => (Instant?)p.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return stamp is { } updatedAt ? PictureRules.VersionOf(updatedAt) : null;
    }

    public async Task<ServicePhotoFile?> FindAsync(Guid serviceId, CancellationToken cancellationToken = default)
    {
        var photo = await db.ServicePhotos.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ServiceId == serviceId, cancellationToken).ConfigureAwait(false);
        if (photo is null)
        {
            return null;
        }

        var active = await db.Services.AsNoTracking()
            .Where(s => s.Id == serviceId)
            .Select(s => (bool?)s.IsActive)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return active is { } isActive
            ? new ServicePhotoFile(photo.ContentType, photo.Bytes, PictureRules.VersionOf(photo.UpdatedAt), isActive)
            : null;
    }

    public async Task<ServicePhotoOutcome> SetAsync(Guid serviceId, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        switch (PictureRules.Check(content.Span))
        {
            case PictureProblem.Empty:
                return ServicePhotoOutcome.Empty;
            case PictureProblem.TooLarge:
                return ServicePhotoOutcome.TooLarge;
            case PictureProblem.NotAPicture:
                return ServicePhotoOutcome.NotAPicture;
        }

        // Holds the service's row until the caller's transaction ends, so two uploads for one service queue up instead
        // of both finding no picture and both adding one (the unique index would refuse the second with an error).
        if (await LockServiceAsync(serviceId, cancellationToken).ConfigureAwait(false) == 0)
        {
            return ServicePhotoOutcome.NoSuchService;
        }

        var contentType = PictureRules.SniffContentType(content.Span)!;
        var now = clock.GetCurrentInstant();
        var photo = await db.ServicePhotos.FirstOrDefaultAsync(p => p.ServiceId == serviceId, cancellationToken).ConfigureAwait(false);
        if (photo is null)
        {
            db.ServicePhotos.Add(new ServicePhoto { ServiceId = serviceId, ContentType = contentType, Bytes = content.ToArray(), UpdatedAt = now });
        }
        else
        {
            photo.ContentType = contentType;
            photo.Bytes = content.ToArray();
            photo.UpdatedAt = PictureRules.NextStamp(now, photo.UpdatedAt);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Service photo set for service {ServiceId}: {Bytes} bytes of {ContentType}", serviceId, content.Length, contentType);
        return ServicePhotoOutcome.Saved;
    }

    public async Task<bool> RemoveAsync(Guid serviceId, CancellationToken cancellationToken = default)
    {
        if (await LockServiceAsync(serviceId, cancellationToken).ConfigureAwait(false) == 0)
        {
            return false;
        }

        // Deleted, not hidden: there is no history of pictures.
        var removed = await db.ServicePhotos.Where(p => p.ServiceId == serviceId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Service photo removed for service {ServiceId}: {Rows} row(s) deleted", serviceId, removed);
        return true;
    }

    /// <summary>A no-change update that takes the row's lock; the count is 0 when the salon has no such service.</summary>
    private Task<int> LockServiceAsync(Guid serviceId, CancellationToken cancellationToken)
        => db.Services.Where(s => s.Id == serviceId).ExecuteUpdateAsync(s => s.SetProperty(m => m.SortOrder, m => m.SortOrder), cancellationToken);
}