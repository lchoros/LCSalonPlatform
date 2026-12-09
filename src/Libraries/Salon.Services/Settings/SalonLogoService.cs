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
/// Reads and writes through the tenant filter, so another salon's logo is simply not there. The log gets ids and sizes
/// only: the file's name is never read. Every change holds the salon's logo for the rest of the caller's transaction, so
/// two uploads at once replace one another instead of both adding one (the unique index would refuse the second).
/// </summary>
internal sealed class SalonLogoService(SalonDbContext db, ITenantContext tenantContext, IClock clock, ILogger<SalonLogoService> logger) : ISalonLogoService
{
    /// <summary>The first half of the advisory lock's key: "the logo of a salon"; the second half names the salon.</summary>
    private const int LogoLockClass = 132;

    /// <summary>
    /// What <see cref="CurrentAsync"/> read in this scope (a request, a job's salon), and for which salon: the side menu,
    /// the top bar, the receipt and each email of a pass ask for it, and one query answers them all. Forgotten when this
    /// service changes the logo; another salon in scope reads its own.
    /// </summary>
    private (Guid? TenantId, SalonLogoEntry? Entry)? _current;

    public async Task<SalonLogoEntry?> CurrentAsync(CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId;
        if (_current is { } known && known.TenantId == tenantId)
        {
            return known.Entry;
        }

        var logo = await db.SalonLogos.AsNoTracking()
            .Select(l => new { l.Id, l.Width, l.Height, l.UpdatedAt })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var entry = logo is null ? null : new SalonLogoEntry(logo.Id, PictureRules.VersionOf(logo.UpdatedAt), new PictureSize(logo.Width, logo.Height));
        _current = (tenantId, entry);
        return entry;
    }

    public async Task<SalonLogoFile?> FindAsync(Guid logoId, CancellationToken cancellationToken = default)
    {
        var logo = await db.SalonLogos.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == logoId, cancellationToken).ConfigureAwait(false);
        return logo is null ? null : new SalonLogoFile(logo.ContentType, logo.Bytes, PictureRules.VersionOf(logo.UpdatedAt));
    }

    public async Task<SalonLogoOutcome> SetAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        switch (PictureRules.Check(content.Span))
        {
            case PictureProblem.Empty:
                return SalonLogoOutcome.Empty;
            case PictureProblem.TooLarge:
                return SalonLogoOutcome.TooLarge;
            case PictureProblem.NotAPicture:
                return SalonLogoOutcome.NotAPicture;
        }

        // A picture whose size its bytes do not say is damaged, or not what it claims: the header could not give it a box.
        if (PictureSize.Read(content.Span) is not { } size)
        {
            return SalonLogoOutcome.NotAPicture;
        }

        await LockLogoAsync(cancellationToken).ConfigureAwait(false);
        _current = null;
        var contentType = PictureRules.SniffContentType(content.Span)!;
        var now = clock.GetCurrentInstant();
        var logo = await db.SalonLogos.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (logo is null)
        {
            logo = new SalonLogo { ContentType = contentType, Bytes = content.ToArray(), Width = size.Width, Height = size.Height, UpdatedAt = now };
            db.SalonLogos.Add(logo);
        }
        else
        {
            logo.ContentType = contentType;
            logo.Bytes = content.ToArray();
            logo.Width = size.Width;
            logo.Height = size.Height;
            // Strictly later than the logo it replaces, whatever the clock says: an address is never reused.
            logo.UpdatedAt = PictureRules.NextStamp(now, logo.UpdatedAt);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Salon logo {LogoId} set: {Bytes} bytes of {ContentType}, {Width}x{Height}", logo.Id, content.Length, contentType, size.Width, size.Height);
        return SalonLogoOutcome.Saved;
    }

    public async Task<bool> RemoveAsync(CancellationToken cancellationToken = default)
    {
        await LockLogoAsync(cancellationToken).ConfigureAwait(false);
        _current = null;
        // Deleted, not hidden: there is no history of logos.
        var removed = await db.SalonLogos.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Salon logo removed: {Rows} row(s) deleted", removed);
        return removed > 0;
    }

    /// <summary>
    /// A transaction-scoped advisory lock on this salon's logo: a salon without one has no row to hold. It is let go when
    /// the caller's transaction ends.
    /// </summary>
    private async Task LockLogoAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("The salon's logo belongs to a salon, but no salon is set.");
        var salonKey = LockKeyOf(tenantId);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LogoLockClass}, {salonKey})", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Four random bytes of the salon's id: two salons sharing a key only ever wait for each other, nothing worse.</summary>
    private static int LockKeyOf(Guid tenantId)
    {
        Span<byte> bytes = stackalloc byte[16];
        tenantId.TryWriteBytes(bytes);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
    }
}