using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Core.Clients;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Booking;
using Salon.Services.Clients;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Services.Payments;
using Salon.Services.Tenancy;

namespace Salon.Services.ClientPortal;

/// <summary>
/// ADR 0083. The code is made, hashed and checked by <see cref="PhoneVerificationRules"/>, the rules a booking uses;
/// nothing about codes is written here a second time. Log lines carry ids, outcomes and counts, never the number,
/// a name or the code.
/// </summary>
internal sealed class ClientPortalService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IMessageTemplateService templates,
    ISmsSender sms,
    ICodeAttempts attempts,
    IMoneyBackService moneyBack,
    IClock clock,
    ILogger<ClientPortalService> logger) : IClientPortalService
{
    /// <summary>More visits ahead than this are not listed; nobody has them.</summary>
    private const int MaxVisits = 50;

    /// <summary>How far back "Past visits" reaches (ADR 0113), in the salon's calendar.</summary>
    public const int PastMonths = 12;

    /// <summary>At most this many past visits are listed, the newest.</summary>
    public const int MaxPastVisits = 20;

    public async Task<Guid> RequestCodeAsync(string? phone, CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("The client's pages belong to a salon, but no tenant is set in the current scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");

        if (!PhoneNumber.TryNormalise(phone, tenant.Currency, out var number) || number is null)
        {
            throw new ArgumentException("The phone number is not valid; use the country code for numbers from abroad.", nameof(phone));
        }

        // The limit a booking has, counted together with bookings and for every number alike: a refusal says nothing
        // about whether the salon knows it.
        var now = clock.GetCurrentInstant();
        var recent = await db.PhoneVerifications
            .CountAsync(v => v.PhoneE164 == number && v.CreatedAt > now.Minus(PhoneVerificationRules.CodeRateWindow), cancellationToken)
            .ConfigureAwait(false);
        if (recent >= PhoneVerificationRules.MaxCodesPerPhone)
        {
            logger.LogWarning("Client portal code refused for tenant {TenantId}: the phone already received {Count} codes in the last hour", tenant.Id, recent);
            throw new PhoneVerificationRateLimitedException();
        }

        // Both paths do the same work: a row, a rendered text. A number without a card gets a row that no six digits
        // can prove, and its text is simply not handed to the provider.
        var known = await CardsProvenWith(number).AnyAsync(cancellationToken).ConfigureAwait(false);
        var code = PhoneVerificationRules.GenerateCode();
        var salt = PhoneVerificationRules.GenerateSalt();
        var pending = new PhoneVerification
        {
            TenantId = tenant.Id,
            Purpose = PhoneVerificationPurpose.ClientPortal,
            PhoneE164 = number,
            CodeSalt = salt,
            CodeHash = PhoneVerificationRules.Hash(salt, known ? code : PhoneVerificationRules.GenerateUnmatchableSecret()),
            ServiceId = null,
            // Nothing is being booked; the column holds the moment of asking.
            Start = now,
            FirstName = string.Empty,
            LastName = string.Empty,
            CreatedAt = now,
            ExpiresAt = now.Plus(PhoneVerificationRules.Lifetime),
        };
        // Texted first, stored after (ADR 0120): a code the provider could not take leaves no row behind.
        var rendered = await templates.RenderAsync(MessageTemplateCatalog.BookingCode, MessageChannel.Sms, tenant.Culture, BookingSmsTokens.Code(tenant.Name, code), cancellationToken).ConfigureAwait(false);
        if (known)
        {
            await sms.SendCodeAsync(new SmsMessage(number, rendered.Body), tenant.Id, PhoneVerificationPurpose.ClientPortal, logger, cancellationToken).ConfigureAwait(false);
        }

        db.PhoneVerifications.Add(pending);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Client portal verification {VerificationId} created for tenant {TenantId}; code handed to a provider: {Sent}", pending.Id, tenant.Id, known);
        return pending.Id;
    }

    public async Task<ClientPortalPendingCode?> FindPendingAsync(Guid verificationId, CancellationToken cancellationToken = default)
        => await db.PhoneVerifications.AsNoTracking()
            .Where(v => v.Id == verificationId && v.Purpose == PhoneVerificationPurpose.ClientPortal)
            .Select(v => new ClientPortalPendingCode(v.Id, v.PhoneE164))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<CodeAgainOutcome> SendCodeAgainAsync(Guid verificationId, CancellationToken cancellationToken = default)
        => await FindPendingAsync(verificationId, cancellationToken).ConfigureAwait(false) is { } pending
            ? await attempts.SendAgainAsync(
                verificationId,
                PhoneVerificationPurpose.ClientPortal,
                deliver: await CardsProvenWith(pending.PhoneE164).AnyAsync(cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false)
            : CodeAgainOutcome.NotPossible;

    public async Task<ClientPortalSignIn> VerifyAsync(Guid verificationId, string? code, CancellationToken cancellationToken = default)
    {
        // A row made for a booking or the waitlist is not a sign-in: here it does not exist.
        var row = await db.PhoneVerifications
            .FirstOrDefaultAsync(v => v.Id == verificationId && v.Purpose == PhoneVerificationPurpose.ClientPortal, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return new ClientPortalSignIn(ClientPortalSignInOutcome.NotFound);
        }

        var outcome = await attempts.CheckAsync(row, code, cancellationToken).ConfigureAwait(false);
        // The attempt that was counted, or the stamp that spends the row: a code opens the door once.
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (outcome != PhoneVerificationOutcome.Verified)
        {
            logger.LogInformation("Client portal verification {VerificationId} refused: {Outcome}", row.Id, outcome);
            return new ClientPortalSignIn(ClientPortalSignInOutcome.Refused);
        }

        var phone = row.PhoneE164;
        var clientId = await CardsProvenWith(phone)
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (clientId is null)
        {
            // The card went between asking and proving (erased, merged, renumbered): the same answer as a wrong code.
            logger.LogInformation("Client portal verification {VerificationId} proven, but no card carries the number any more", row.Id);
            return new ClientPortalSignIn(ClientPortalSignInOutcome.Refused);
        }

        logger.LogInformation("Client {ClientId} signed in to the client portal of tenant {TenantId} with verification {VerificationId}", clientId, row.TenantId, row.Id);
        return new ClientPortalSignIn(ClientPortalSignInOutcome.SignedIn, clientId);
    }

    public async Task<ClientPortalClient?> FindClientAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default)
    {
        var card = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId && c.ErasedAt == null && c.MergedIntoClientId == null && c.Phone != null)
            .Select(c => new { c.FirstName, c.LastName, c.Phone, c.Email, c.MarketingConsent, c.SessionsValidFrom })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // A sign-in from before the cut-off was taken back: signed out somewhere, or the number is no longer the one
        // proven. One that began in the very instant of the cut-off is taken back too: when in doubt, ask again.
        return card?.Phone is null || card.SessionsValidFrom >= signedInAt
            ? null
            : new ClientPortalClient(clientId, card.FirstName, card.LastName, card.Phone, card.Email, card.MarketingConsent);
    }

    public async Task SignOutEverywhereAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        var card = await db.Clients.FirstOrDefaultAsync(c => c.Id == clientId, cancellationToken).ConfigureAwait(false);
        if (card is null)
        {
            return;
        }

        // Not UpdatedAt: nothing about the person changed, and the desk's "last changed" should not move.
        var now = clock.GetCurrentInstant();
        card.SessionsValidFrom = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // A personal link left in a browser's history or a shared inbox opens nothing after this (ADR 0113); the next
        // message carries a new one, and the page sends one on request.
        await db.ClientAccessLinks
            .Where(l => l.ClientId == clientId && l.RevokedAt == null)
            .ExecuteUpdateAsync(l => l.SetProperty(x => x.RevokedAt, now), cancellationToken)
            .ConfigureAwait(false);
        logger.LogInformation("Client {ClientId} signed out of the client portal of tenant {TenantId} on every device", clientId, card.TenantId);
    }

    public async Task<IReadOnlyList<ClientPortalVisit>?> GetUpcomingVisitsAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default)
    {
        if ((await FindClientAsync(clientId, signedInAt, cancellationToken).ConfigureAwait(false))?.PhoneE164 is not { } phone)
        {
            return null;
        }

        var now = clock.GetCurrentInstant();
        var holding = AppointmentStateMachine.Active.ToArray();
        // Every card with the proven number, not only the one the session hangs on: today a number is on one card per
        // salon (ADR 0011), and the day a family may share one, their visits are here without this query changing.
        var cards = CardsWith(phone).Select(c => c.Id);
        var rows = await db.Appointments.AsNoTracking()
            .Where(a => cards.Contains(a.ClientId) && holding.Contains(a.Status) && a.Start > now)
            .OrderBy(a => a.Start)
            .ThenBy(a => a.Id)
            .Take(MaxVisits)
            .Select(a => new
            {
                a.Id,
                a.Start,
                a.End,
                a.PublicToken,
                ServiceName = db.Services.Where(s => s.Id == a.ServiceId).Select(s => s.Name).FirstOrDefault(),
                StaffName = db.StaffMembers.Where(s => s.Id == a.StaffMemberId).Select(s => s.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(r => new ClientPortalVisit(r.Id, r.ServiceName ?? string.Empty, r.StaffName ?? string.Empty, r.Start, r.End, r.PublicToken))];
    }

    public async Task<IReadOnlyList<ClientPortalPastVisit>?> GetPastVisitsAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default)
    {
        if ((await FindClientAsync(clientId, signedInAt, cancellationToken).ConfigureAwait(false))?.PhoneE164 is not { } phone)
        {
            return null;
        }

        var now = clock.GetCurrentInstant();
        var from = await PastFromAsync(now, cancellationToken).ConfigureAwait(false);
        var cards = CardsWith(phone).Select(c => c.Id);
        var rows = await db.Appointments.AsNoTracking()
            .Where(a => cards.Contains(a.ClientId) && a.Start <= now && a.Start >= from)
            .OrderByDescending(a => a.Start)
            .ThenByDescending(a => a.Id)
            .Take(MaxPastVisits)
            .Select(a => new
            {
                a.Id,
                a.Start,
                a.Status,
                Service = db.Services.Where(s => s.Id == a.ServiceId).Select(s => new { s.Id, s.Name, s.IsActive }).FirstOrDefault(),
                StaffName = db.StaffMembers.Where(s => s.Id == a.StaffMemberId).Select(s => s.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(r => new ClientPortalPastVisit(
            r.Id,
            r.Service?.Name ?? string.Empty,
            r.Service is { IsActive: true } offered ? offered.Id : null,
            r.StaffName ?? string.Empty,
            r.Start,
            StateOf(r.Status)))];
    }

    public async Task<IReadOnlyList<CancelledVisitMoney>?> GetCancelledVisitMoneyAsync(Guid clientId, Instant signedInAt, CancellationToken cancellationToken = default)
    {
        if ((await FindClientAsync(clientId, signedInAt, cancellationToken).ConfigureAwait(false))?.PhoneE164 is not { } phone)
        {
            return null;
        }

        var cards = await CardsWith(phone).Select(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return await moneyBack.ListForClientsAsync(cards, await PastFromAsync(clock.GetCurrentInstant(), cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where "the last twelve months" begin, in the salon's calendar.</summary>
    private async Task<Instant> PastFromAsync(Instant now, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId is { } tenantId ? await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false) : null;
        var zone = (tenant is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId)) ?? DateTimeZone.Utc;
        return now.InZone(zone).Date.PlusMonths(-PastMonths).AtStartOfDayInZone(zone).ToInstant();
    }

    /// <summary>How a visit ended, as its client is told: the salon's words for its own records are not theirs.</summary>
    public static ClientPortalVisitState StateOf(AppointmentStatus status) => status switch
    {
        AppointmentStatus.Completed => ClientPortalVisitState.Done,
        AppointmentStatus.NoShow => ClientPortalVisitState.Missed,
        AppointmentStatus.CancelledByClient or AppointmentStatus.CancelledBySalon => ClientPortalVisitState.Cancelled,
        _ => ClientPortalVisitState.Unrecorded,
    };

    /// <summary>
    /// The cards a code texted to the number may open: not one where the number was only typed, which may be a stranger's
    /// mistake (ADR 0155).
    /// </summary>
    private IQueryable<Client> CardsProvenWith(string phone) => CardsWith(phone).Where(c => !c.PhoneUnproven);

    /// <summary>The cards a number opens: the ones that carry it and are still a person the salon serves.</summary>
    private IQueryable<Client> CardsWith(string phone)
        => db.Clients.AsNoTracking().Where(c => c.Phone == phone && c.ErasedAt == null && c.MergedIntoClientId == null);
}