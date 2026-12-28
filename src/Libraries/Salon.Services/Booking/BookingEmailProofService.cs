using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Booking;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Clients;
using Salon.Services.Tenancy;

namespace Salon.Services.Booking;

/// <summary>
/// "Get started" (ADR 0153): a client who is booking proves their email address before anything else is asked. The code,
/// its life, its attempts and its hourly limit are those of a booking code (ADR 0014, ADR 0149). Asking says nothing
/// about whether the address is known here; only the person who holds it, and so the code, learns that.
/// </summary>
public interface IBookingEmailProofService
{
    /// <summary>
    /// Emails a code to <paramref name="email"/> and answers with the id of its row, or null when the salon has no such
    /// service. Throws <see cref="ArgumentException"/> for something that is no address,
    /// <see cref="PhoneVerificationRateLimitedException"/> and <see cref="VerificationCodeNotSentException"/> as a booking does.
    /// </summary>
    Task<Guid?> RequestCodeAsync(Guid serviceId, string? email, CancellationToken cancellationToken = default);

    /// <summary>What the code page shows; null when the id is not such a row of this salon.</summary>
    Task<PendingEmailProof?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Checks the code. A right one spends the row: the address counts as proven once.</summary>
    Task<EmailProof> VerifyAsync(Guid id, string? code, CancellationToken cancellationToken = default);
}

public sealed record PendingEmailProof(Guid Id, string MaskedEmail, bool IsUsable);

/// <param name="Outcome">Null when the id is not such a row of this salon.</param>
/// <param name="Email">The proven address; set only when the code was right in this call.</param>
/// <param name="ClientId">The card that holds it and can be signed in; null for a new client.</param>
public sealed record EmailProof(PhoneVerificationOutcome? Outcome, int AttemptsLeft = 0, string? Email = null, Guid? ClientId = null)
{
    /// <summary>Keeps the address out of any log line that prints the record.</summary>
    public override string ToString() => $"{nameof(EmailProof)} {{ Outcome = {Outcome} }}";
}

internal sealed class BookingEmailProofService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IVerificationCodeSender codes,
    ICodeAttempts attempts,
    IClock clock,
    ILogger<BookingEmailProofService> logger) : IBookingEmailProofService
{
    public async Task<Guid?> RequestCodeAsync(Guid serviceId, string? email, CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("Online booking is per salon, but no tenant is set in the current scope.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
        if (!EmailAddress.TryNormalise(email, out var address) || address is null)
        {
            throw new ArgumentException("An email address is required: the code is sent to it.", nameof(email));
        }

        if (!await db.Services.AnyAsync(s => s.Id == serviceId && s.IsActive, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var now = clock.GetCurrentInstant();
        var recent = await db.PhoneVerifications.CodesSentTo(CodeChannel.Email, string.Empty, address, now).CountAsync(cancellationToken).ConfigureAwait(false);
        if (recent >= PhoneVerificationRules.MaxCodesPerPhone)
        {
            logger.LogWarning("Email proof refused for tenant {TenantId}: the address already had {Count} codes in the last hour", tenant.Id, recent);
            throw new PhoneVerificationRateLimitedException(CodeChannel.Email);
        }

        var code = PhoneVerificationRules.GenerateCode();
        var salt = PhoneVerificationRules.GenerateSalt();
        var row = new PhoneVerification
        {
            TenantId = tenant.Id,
            Purpose = PhoneVerificationPurpose.BookingEmail,
            Channel = CodeChannel.Email,
            // No number is known yet; the service is the one being booked.
            PhoneE164 = string.Empty,
            Email = address,
            ServiceId = serviceId,
            CodeSalt = salt,
            CodeHash = PhoneVerificationRules.Hash(salt, code),
            Start = now,
            FirstName = string.Empty,
            LastName = string.Empty,
            CreatedAt = now,
            ExpiresAt = now.Plus(PhoneVerificationRules.Lifetime),
        };

        // Sent first, stored after (ADR 0120).
        await codes.SendAsync(CodeChannel.Email, tenant, string.Empty, address, code, PhoneVerificationPurpose.BookingEmail, cancellationToken).ConfigureAwait(false);
        db.PhoneVerifications.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Email proof {VerificationId} created for tenant {TenantId}", row.Id, tenant.Id);
        return row.Id;
    }

    public async Task<PendingEmailProof?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var row = await Rows().AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null
            ? null
            : new PendingEmailProof(row.Id, EmailAddress.Mask(row.Email!), row.VerifiedAt is null && !PhoneVerificationRules.IsDead(row) && !PhoneVerificationRules.IsExpired(row, clock.GetCurrentInstant()));
    }

    public async Task<EmailProof> VerifyAsync(Guid id, string? code, CancellationToken cancellationToken = default)
    {
        var row = await Rows().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return new EmailProof(null);
        }

        var outcome = await attempts.CheckAsync(row, code, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (outcome != PhoneVerificationOutcome.Verified)
        {
            return new EmailProof(outcome, PhoneVerificationRules.AttemptsLeft(row));
        }

        // A card without a number cannot be signed in (ADR 0102): that client fills the form in once more.
        var card = await db.Clients.AsNoTracking()
            .Where(c => c.Email == row.Email && c.Phone != null && c.ErasedAt == null && c.MergedIntoClientId == null)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        logger.LogInformation("Email proof {VerificationId} passed for tenant {TenantId}; known client: {Known}", row.Id, row.TenantId, card is not null);
        return new EmailProof(outcome, Email: row.Email, ClientId: card);
    }

    /// <summary>A code made for anything else does not exist here.</summary>
    private IQueryable<PhoneVerification> Rows() => db.PhoneVerifications.Where(v => v.Purpose == PhoneVerificationPurpose.BookingEmail && v.Email != null);
}