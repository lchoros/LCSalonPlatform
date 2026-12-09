using Microsoft.EntityFrameworkCore;
using Salon.Core.Identity;
using Salon.Data;

namespace Salon.Services.Identity;

internal sealed class OwnLookService(SalonDbContext db) : IOwnLookService
{
    public async Task<Look> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var look = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive)
            .Select(u => (Look?)u.Look)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // A value written by a later version and read by this one is shown as the default rather than half understood.
        return look is { } known && Enum.IsDefined(known) ? known : Look.Light;
    }

    public async Task<bool> SetAsync(Guid userId, Look look, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(look))
        {
            throw new ArgumentOutOfRangeException(nameof(look), look, "Not a look on offer.");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return false;
        }

        user.Look = look;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}