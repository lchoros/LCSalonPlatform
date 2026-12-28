using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Booking;
using Salon.Core.Clients;
using Salon.Data;
using Salon.Services.Clients;

namespace Salon.Services.Booking;

/// <summary>
/// The card an online booking or waitlist request goes on, found or made in one place (ADR 0149, ADR 0155). Log lines
/// carry ids only.
/// </summary>
public interface IOnlineClientCards
{
    /// <summary>
    /// The card for what <paramref name="pending"/> carries, and whether its code proved it, so that it may sign the
    /// client in. An emailed code proves the card that holds the address when the person is the same, a texted one the
    /// card of the number; a new card is made from what was typed and so is the client's own. A card found by its number
    /// alone after an emailed code takes the booking but is not proven. A row without any code proves nothing; its
    /// caller ignores the answer.
    /// </summary>
    Task<(Guid Id, bool Proven)> FindOrCreateAsync(PhoneVerification pending, CancellationToken cancellationToken = default);

    /// <summary>Whether the address is on the card of somebody other than the person who typed <paramref name="pending"/>.</summary>
    Task<bool> IsAddressOfSomebodyElseAsync(PhoneVerification pending, CancellationToken cancellationToken = default);

    /// <summary>
    /// Frees a number that somebody else typed on their card by mistake, once a text has proven whose it is. False when
    /// no card had to give it up.
    /// </summary>
    Task<bool> TakeOffMistypedNumberAsync(PhoneVerification proven, CancellationToken cancellationToken = default);
}

internal sealed class OnlineClientCards(SalonDbContext db, IClientService clients, IClock clock, ILogger<OnlineClientCards> logger) : IOnlineClientCards
{
    public async Task<(Guid Id, bool Proven)> FindOrCreateAsync(PhoneVerification pending, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Channel == CodeChannel.Email
            && await HolderOfAddressAsync(pending, cancellationToken).ConfigureAwait(false) is { } holder
            && OnlineClientRules.IsHolderOfAddress(holder, pending))
        {
            await KeepTypedNumberAsync(holder, pending, cancellationToken).ConfigureAwait(false);
            await KeepConsentAsync(holder, pending, cancellationToken).ConfigureAwait(false);
            return (holder.Id, true);
        }

        var provesNumber = OnlineClientRules.ProvesNumber(pending);
        await TakeOffMistypedNumberAsync(pending, cancellationToken).ConfigureAwait(false);
        var carrier = await db.Clients.FirstOrDefaultAsync(c => c.Phone == pending.PhoneE164, cancellationToken).ConfigureAwait(false);
        if (carrier is not null)
        {
            if (provesNumber && carrier.PhoneUnproven)
            {
                carrier.PhoneUnproven = false;
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            await KeepConsentAsync(carrier, pending, cancellationToken).ConfigureAwait(false);
            return (carrier.Id, pending.Channel == CodeChannel.Text);
        }

        // Another card may already own the email (a family sharing one address); the phone decides, the email is then left off.
        var email = pending.Email;
        if (email is not null && await db.Clients.AnyAsync(c => c.Email == email, cancellationToken).ConfigureAwait(false))
        {
            logger.LogInformation("Email of the new online client is already on another card in tenant {TenantId}; stored without it", pending.TenantId);
            email = null;
        }

        var created = await clients.CreateAsync(
            new CreateClientRequest(pending.FirstName, pending.LastName, pending.PhoneE164, email, MarketingConsent: pending.MarketingConsent, MarketingConsentWording: pending.ConsentWording)
            {
                PhoneUnproven = !provesNumber,
            },
            cancellationToken).ConfigureAwait(false);
        return (created, true);
    }

    public async Task<bool> IsAddressOfSomebodyElseAsync(PhoneVerification pending, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        return await HolderOfAddressAsync(pending, cancellationToken).ConfigureAwait(false) is { } holder && !OnlineClientRules.IsHolderOfAddress(holder, pending);
    }

    public async Task<bool> TakeOffMistypedNumberAsync(PhoneVerification proven, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proven);
        if (!OnlineClientRules.ProvesNumber(proven)
            || await db.Clients.FirstOrDefaultAsync(c => c.Phone == proven.PhoneE164, cancellationToken).ConfigureAwait(false) is not { } carrier
            || !OnlineClientRules.WasTypedByMistake(carrier, proven))
        {
            return false;
        }

        // Its real owner is here. The number leaves the card it was typed on, before the unique index sees it twice.
        carrier.Phone = null;
        carrier.PhoneUnproven = false;
        carrier.UpdatedAt = clock.GetCurrentInstant();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("The unproven number of client {ClientId} in tenant {TenantId} was proven by somebody else and taken off the card", carrier.Id, proven.TenantId);
        return true;
    }

    private async Task<Client?> HolderOfAddressAsync(PhoneVerification pending, CancellationToken cancellationToken)
        => pending.Email is { } email
            ? await db.Clients.FirstOrDefaultAsync(c => c.Email == email && c.ErasedAt == null && c.MergedIntoClientId == null, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>
    /// A card without a number, or with one nobody proved, takes the one typed now: this is how a client puts a mistyped
    /// number right. A number the salon entered or a text proved is left as it is, and so is one on another card.
    /// </summary>
    private async Task KeepTypedNumberAsync(Client card, PhoneVerification pending, CancellationToken cancellationToken)
    {
        if (card.Phone == pending.PhoneE164
            || (card.Phone is not null && !card.PhoneUnproven)
            || await db.Clients.AnyAsync(c => c.Phone == pending.PhoneE164, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        card.Phone = pending.PhoneE164;
        card.PhoneUnproven = true;
        card.UpdatedAt = clock.GetCurrentInstant();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A tick for marketing on the form is recorded on a card that does not carry the consent yet.</summary>
    private async Task KeepConsentAsync(Client card, PhoneVerification pending, CancellationToken cancellationToken)
    {
        if (pending.MarketingConsent && !card.MarketingConsent)
        {
            await clients.SetMarketingConsentAsync(card.Id, granted: true, pending.ConsentWording, cancellationToken).ConfigureAwait(false);
        }
    }
}