using Microsoft.EntityFrameworkCore;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Catalog;
using Salon.Services.Settings;

namespace Salon.Services.Payments;

/// <summary>The one place that knows whose rule a deposit follows (ADR 0170), for the current salon.</summary>
public interface IDepositTermsService
{
    /// <summary>
    /// The terms for a client, or for anybody with null. Pass a client only when the booking will be made for that card
    /// and the person has proven that it is theirs: the answer shows whether the salon treats them differently.
    /// </summary>
    Task<DepositTerms> ForAsync(Guid? clientId, CancellationToken cancellationToken = default);

    /// <summary>How the deposit of this visit for the client compares with what anybody is shown for it.</summary>
    Task<DepositChange> CompareAsync(IReadOnlyList<VisitPart> parts, Guid clientId, CancellationToken cancellationToken = default);
}

internal sealed class DepositTermsService(SalonDbContext db, ISettingService settings, IServiceOfferingResolver offerings) : IDepositTermsService
{
    public async Task<DepositTerms> ForAsync(Guid? clientId, CancellationToken cancellationToken = default)
    {
        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken).ConfigureAwait(false);
        var own = clientId is null
            ? null
            : await db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.DepositPercent).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return new DepositTerms(rules.DefaultDepositPercent, own);
    }

    public async Task<DepositChange> CompareAsync(IReadOnlyList<VisitPart> parts, Guid clientId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var terms = await ForAsync(clientId, cancellationToken).ConfigureAwait(false);
        if (terms.ClientOwn is null)
        {
            return DepositChange.None;
        }

        var ids = parts.Select(p => p.ServiceId).ToList();
        var percents = await db.Services.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DepositPercent, cancellationToken).ConfigureAwait(false);
        var (shown, asked) = (0m, 0m);
        foreach (var part in parts)
        {
            // The price as the page shows it: the chosen person's, or the lowest under "anyone" (ADR 0018).
            var price = part.StaffMemberId is { } person
                ? (await offerings.ResolveAsync(part.ServiceId, person, cancellationToken).ConfigureAwait(false)).Price
                : (await offerings.PriceSpansAsync([part.ServiceId], cancellationToken).ConfigureAwait(false))[part.ServiceId].Min;
            shown += terms.ForAnybody.Amount(price, percents[part.ServiceId]);
            asked += terms.Amount(price, percents[part.ServiceId]);
        }

        return asked == shown ? DepositChange.None : asked > shown ? DepositChange.Higher : DepositChange.Lower;
    }
}