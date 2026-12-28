using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Clients;
using Salon.Services.Tenancy;

namespace Salon.Services.Booking;

/// <summary>
/// Whose visit a link is about (ADR 0154). The link says which visit; a signed-in client may open it when it is theirs,
/// and anybody else proves it with a code sent to the contact on the visit's card. Nothing here is typed by the visitor
/// but the code, and nothing about the visit is told before it.
/// </summary>
public interface IVisitOwnerService
{
    /// <summary>
    /// Whether the client signed in as <paramref name="clientId"/> since <paramref name="signedInAt"/> may open the visit
    /// behind the link. Null for nobody signed in.
    /// </summary>
    Task<VisitAccess> CheckAsync(string? publicToken, Guid? clientId, Instant? signedInAt, CancellationToken cancellationToken = default);

    /// <summary>What the page that offers the code may say.</summary>
    Task<VisitOwnerPrompt> FindAsync(string? publicToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a code to the contact on the visit's card and answers with the id of its row; null when no code can be sent
    /// (see <see cref="FindAsync"/>). Throws <see cref="PhoneVerificationRateLimitedException"/> and
    /// <see cref="VerificationCodeNotSentException"/> as a booking does.
    /// </summary>
    Task<Guid?> RequestCodeAsync(string? publicToken, CancellationToken cancellationToken = default);

    /// <summary>What the code page shows; null when the id is not a code for this visit.</summary>
    Task<PendingVisitOwner?> FindPendingAsync(string? publicToken, Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// "Send again" (ADR 0166). <see cref="CodeAgainOutcome.NotPossible"/> also when no code would be offered now, or the
    /// card no longer has the contact the first one went to.
    /// </summary>
    Task<CodeAgainOutcome> SendCodeAgainAsync(string? publicToken, Guid id, CancellationToken cancellationToken = default);

    /// <summary>Checks the code. The right one names the card to sign in.</summary>
    Task<VisitOwnerProof> VerifyAsync(string? publicToken, Guid id, string? code, CancellationToken cancellationToken = default);
}

public enum VisitAccess
{
    /// <summary>No visit of this salon has this link.</summary>
    Unknown = 0,

    Owner = 1,

    /// <summary>Nobody is signed in, or the sign-in no longer stands.</summary>
    SignInNeeded = 2,

    /// <summary>Somebody is signed in whose visit it is not.</summary>
    OtherClient = 3,
}

public enum VisitOwnerState
{
    /// <summary>Unknown or malformed link.</summary>
    Invalid = 0,

    /// <summary>A code can be sent.</summary>
    Open = 1,

    /// <summary>The card has neither an address nor a number: only the salon can help.</summary>
    NoContact = 2,

    /// <summary>Cancelled or completed.</summary>
    Over = 3,

    Started = 4,
}

/// <param name="MaskedContact">Where the code would go; set only for <see cref="VisitOwnerState.Open"/>.</param>
public sealed record VisitOwnerPrompt(VisitOwnerState State, CodeChannel Channel = CodeChannel.Email, string? MaskedContact = null);

public sealed record PendingVisitOwner(CodeChannel Channel, string MaskedContact, bool IsUsable);

/// <param name="Outcome">Null when the id is not a code for this visit.</param>
/// <param name="ClientId">The visit's card; set only when the code was right in this call.</param>
public sealed record VisitOwnerProof(PhoneVerificationOutcome? Outcome, int AttemptsLeft = 0, Guid? ClientId = null);

internal sealed class VisitOwnerService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ITextCodeAvailability textCodes,
    IVerificationCodeSender codes,
    ICodeAttempts attempts,
    IClock clock,
    ILogger<VisitOwnerService> logger) : IVisitOwnerService
{
    public async Task<VisitAccess> CheckAsync(string? publicToken, Guid? clientId, Instant? signedInAt, CancellationToken cancellationToken = default)
    {
        if (await VisitAsync(publicToken, cancellationToken).ConfigureAwait(false) is not { } visit)
        {
            return VisitAccess.Unknown;
        }

        // A card with an address and no number signs in here too: the visit is all it opens (ADR 0102 needs the number to book).
        var card = clientId is null || signedInAt is null
            ? null
            : await db.Clients.AsNoTracking()
                .Where(c => c.Id == clientId && c.ErasedAt == null && c.MergedIntoClientId == null)
                .Select(c => new { c.Phone, c.SessionsValidFrom })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        if (card is null || card.SessionsValidFrom >= signedInAt)
        {
            return VisitAccess.SignInNeeded;
        }

        // The same number is the same client, as on "My bookings" (ADR 0083).
        return visit.ClientId == clientId || (card.Phone is not null && card.Phone == visit.Phone) ? VisitAccess.Owner : VisitAccess.OtherClient;
    }

    public async Task<VisitOwnerPrompt> FindAsync(string? publicToken, CancellationToken cancellationToken = default)
    {
        if (await VisitAsync(publicToken, cancellationToken).ConfigureAwait(false) is not { } visit)
        {
            return new VisitOwnerPrompt(VisitOwnerState.Invalid);
        }

        if (!AppointmentStateMachine.IsActive(visit.Status))
        {
            return new VisitOwnerPrompt(VisitOwnerState.Over);
        }

        if (visit.Start <= clock.GetCurrentInstant())
        {
            return new VisitOwnerPrompt(VisitOwnerState.Started);
        }

        return ChannelFor(visit) is { } channel
            ? new VisitOwnerPrompt(VisitOwnerState.Open, channel, Mask(channel, visit.Phone, visit.Email))
            : new VisitOwnerPrompt(VisitOwnerState.NoContact);
    }

    public async Task<Guid?> RequestCodeAsync(string? publicToken, CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("A visit belongs to a salon, but no tenant is set in the current scope.");
        var prompt = await FindAsync(publicToken, cancellationToken).ConfigureAwait(false);
        if (prompt.State != VisitOwnerState.Open || await VisitAsync(publicToken, cancellationToken).ConfigureAwait(false) is not { } visit)
        {
            return null;
        }

        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
        // Only the contact the code goes to is on the row: that is what the code proves.
        var phone = prompt.Channel == CodeChannel.Text ? visit.Phone! : string.Empty;
        var email = prompt.Channel == CodeChannel.Email ? visit.Email : null;
        var now = clock.GetCurrentInstant();
        var recent = await db.PhoneVerifications.CodesSentTo(prompt.Channel, phone, email, now).CountAsync(cancellationToken).ConfigureAwait(false);
        if (recent >= PhoneVerificationRules.MaxCodesPerPhone)
        {
            logger.LogWarning("Code for visit {AppointmentId} of tenant {TenantId} refused: its contact already had {Count} codes in the last hour", visit.Id, tenantId, recent);
            throw new PhoneVerificationRateLimitedException(prompt.Channel);
        }

        var code = PhoneVerificationRules.GenerateCode();
        var salt = PhoneVerificationRules.GenerateSalt();
        var row = new PhoneVerification
        {
            TenantId = tenantId,
            Purpose = PhoneVerificationPurpose.VisitOwner,
            Channel = prompt.Channel,
            PhoneE164 = phone,
            Email = email,
            ServiceId = visit.ServiceId,
            AppointmentId = visit.Id,
            CodeSalt = salt,
            CodeHash = PhoneVerificationRules.Hash(salt, code),
            Start = now,
            FirstName = string.Empty,
            LastName = string.Empty,
            CreatedAt = now,
            ExpiresAt = now.Plus(PhoneVerificationRules.Lifetime),
        };

        // Sent first, stored after (ADR 0120).
        await codes.SendAsync(prompt.Channel, tenant, phone, email, code, PhoneVerificationPurpose.VisitOwner, cancellationToken).ConfigureAwait(false);
        db.PhoneVerifications.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Code {VerificationId} for visit {AppointmentId} of tenant {TenantId} sent by {Channel}", row.Id, visit.Id, tenantId, prompt.Channel);
        return row.Id;
    }

    public async Task<PendingVisitOwner?> FindPendingAsync(string? publicToken, Guid id, CancellationToken cancellationToken = default)
    {
        if (await VisitAsync(publicToken, cancellationToken).ConfigureAwait(false) is not { } visit
            || await Rows(visit.Id).AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false) is not { } row)
        {
            return null;
        }

        var usable = StillTheirs(row, visit) && row.VerifiedAt is null && !PhoneVerificationRules.IsDead(row) && !PhoneVerificationRules.IsExpired(row, clock.GetCurrentInstant());
        return new PendingVisitOwner(row.Channel, Mask(row.Channel, row.PhoneE164, row.Email), usable);
    }

    public async Task<CodeAgainOutcome> SendCodeAgainAsync(string? publicToken, Guid id, CancellationToken cancellationToken = default)
        => (await FindAsync(publicToken, cancellationToken).ConfigureAwait(false)).State == VisitOwnerState.Open
            && await VisitAsync(publicToken, cancellationToken).ConfigureAwait(false) is { } visit
            && await Rows(visit.Id).AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false) is { } row
            && StillTheirs(row, visit)
            ? await attempts.SendAgainAsync(id, PhoneVerificationPurpose.VisitOwner, cancellationToken: cancellationToken).ConfigureAwait(false)
            : CodeAgainOutcome.NotPossible;

    public async Task<VisitOwnerProof> VerifyAsync(string? publicToken, Guid id, string? code, CancellationToken cancellationToken = default)
    {
        if (await VisitAsync(publicToken, cancellationToken).ConfigureAwait(false) is not { } visit
            || await Rows(visit.Id).FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false) is not { } row)
        {
            return new VisitOwnerProof(null);
        }

        // The salon changed the card, or gave the visit to somebody else, after the code went out: it proves the old contact.
        if (!StillTheirs(row, visit))
        {
            return new VisitOwnerProof(PhoneVerificationOutcome.Expired);
        }

        var outcome = await attempts.CheckAsync(row, code, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (outcome != PhoneVerificationOutcome.Verified)
        {
            return new VisitOwnerProof(outcome, PhoneVerificationRules.AttemptsLeft(row));
        }

        logger.LogInformation("Code {VerificationId} proved the client of visit {AppointmentId}", row.Id, visit.Id);
        return new VisitOwnerProof(outcome, ClientId: visit.ClientId);
    }

    /// <summary>
    /// By email, which is free, unless the host texts every code or the card has no address (ADR 0149). A number nobody
    /// proved is texted only when there is no address to use instead (ADR 0155).
    /// </summary>
    private CodeChannel? ChannelFor(Visit visit) => visit switch
    {
        { Phone: not null } when (textCodes.IsOn && !visit.PhoneUnproven) || visit.Email is null => CodeChannel.Text,
        { Email: not null } => CodeChannel.Email,
        _ => null,
    };

    private static bool StillTheirs(PhoneVerification row, Visit visit)
        => row.Channel == CodeChannel.Text ? row.PhoneE164 == visit.Phone : row.Email == visit.Email;

    private static string Mask(CodeChannel channel, string? phone, string? email)
        => channel == CodeChannel.Text ? PhoneNumber.Mask(phone!) : EmailAddress.Mask(email!);

    /// <summary>A code made for anything else, or for another visit, does not exist here.</summary>
    private IQueryable<PhoneVerification> Rows(Guid appointmentId)
        => db.PhoneVerifications.Where(v => v.Purpose == PhoneVerificationPurpose.VisitOwner && v.AppointmentId == appointmentId);

    private async Task<Visit?> VisitAsync(string? publicToken, CancellationToken cancellationToken)
        => PublicBookingToken.LooksValid(publicToken)
            ? await db.Appointments.AsNoTracking()
                .Where(a => a.PublicToken == publicToken)
                .Join(db.Clients, a => a.ClientId, c => c.Id, (a, c) => new Visit(a.Id, a.ServiceId, a.Status, a.Start, c.Id, c.Phone, c.PhoneUnproven, c.Email))
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
            : null;

    private sealed record Visit(Guid Id, Guid ServiceId, AppointmentStatus Status, Instant Start, Guid ClientId, string? Phone, bool PhoneUnproven, string? Email)
    {
        /// <summary>Keeps the phone and email out of any log line that prints the record.</summary>
        public override string ToString() => $"{nameof(Visit)} {{ Id = {Id} }}";
    }
}