using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Booking;
using Salon.Data;
using Salon.Services.Tenancy;

namespace Salon.Services.Booking;

/// <summary>
/// One attempt to prove a contact, whatever it is for (ADR 0166): the page a client types a code on, the codes sent for it
/// and the wrong tries. "Send again" adds a code to the attempt; its page, what it carries and its tries stay. Every
/// service that takes a code checks it here, so the rule is written once.
/// </summary>
public interface ICodeAttempts
{
    /// <summary>What the page may offer; null when the attempt cannot have another code, or is not this salon's.</summary>
    Task<CodeAgain?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends one more code to the contact the first one went to. Throws <see cref="VerificationCodeNotSentException"/>
    /// when the provider fails; the attempt is then as it was.
    /// </summary>
    /// <param name="purpose">What the page is for: an attempt made for anything else does not exist here.</param>
    /// <param name="deliver">False for a contact nobody here has: everything looks the same, but nothing is sent and no code fits.</param>
    Task<CodeAgainOutcome> SendAgainAsync(Guid id, PhoneVerificationPurpose purpose, bool deliver = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks a typed code against every valid code of the attempt. The caller saves <paramref name="row"/>, in the
    /// transaction it runs in; until then others trying the same attempt wait, so no try goes uncounted.
    /// </summary>
    Task<PhoneVerificationOutcome> CheckAsync(PhoneVerification row, string? code, CancellationToken cancellationToken = default);
}

/// <param name="WaitSeconds">How long before the next code may go; zero for now.</param>
/// <param name="IsLimitReached">This attempt alone had as many codes as a contact gets in an hour.</param>
/// <param name="ExpiresAt">When the newest code runs out; it may have passed.</param>
public sealed record CodeAgain(CodeChannel Channel, int WaitSeconds, bool IsLimitReached, Instant ExpiresAt);

public enum CodeAgainOutcome
{
    Sent = 1,
    TooSoon = 2,
    LimitReached = 3,

    /// <summary>Proven already, out of tries, or not there at all.</summary>
    NotPossible = 4,
}

internal sealed class CodeAttempts(
    SalonDbContext db,
    ITenantLookup tenantLookup,
    IVerificationCodeSender sender,
    IClock clock,
    ILogger<CodeAttempts> logger) : ICodeAttempts
{
    public async Task<CodeAgain?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var row = await db.PhoneVerifications.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is null || !PhoneVerificationRules.CanSendAgain(row))
        {
            return null;
        }

        // Only this attempt's own codes: a page that counted the others would tell whoever types an address that its owner
        // has just asked for some. Pressing the button counts them all.
        var now = clock.GetCurrentInstant();
        var own = await CodesOf(row).CountAsync(v => v.CreatedAt > now - PhoneVerificationRules.CodeRateWindow, cancellationToken).ConfigureAwait(false);
        return new CodeAgain(row.Channel, (int)Math.Ceiling(PhoneVerificationRules.WaitToSendAgain(row, now).TotalSeconds), own >= PhoneVerificationRules.MaxCodesPerPhone, row.ExpiresAt);
    }

    public async Task<CodeAgainOutcome> SendAgainAsync(Guid id, PhoneVerificationPurpose purpose, bool deliver = true, CancellationToken cancellationToken = default)
    {
        // The lock is held until the code is sent and stored: a button pressed twice sends one.
        if (await db.PhoneVerifications.FirstOrDefaultAsync(v => v.Id == id && v.Purpose == purpose, cancellationToken).ConfigureAwait(false) is not { } row
            || !await LockAsync(row, cancellationToken).ConfigureAwait(false)
            || !PhoneVerificationRules.CanSendAgain(row))
        {
            return CodeAgainOutcome.NotPossible;
        }

        if (await IsLimitReachedAsync(row, cancellationToken).ConfigureAwait(false))
        {
            logger.LogWarning("Another code for {VerificationId} refused for tenant {TenantId}: its contact had them all for this hour", row.Id, row.TenantId);
            return CodeAgainOutcome.LimitReached;
        }

        if (PhoneVerificationRules.WaitToSendAgain(row, clock.GetCurrentInstant()) > Duration.Zero)
        {
            return CodeAgainOutcome.TooSoon;
        }

        var tenant = await tenantLookup.FindByIdAsync(row.TenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {row.TenantId} does not exist.");
        var code = PhoneVerificationRules.GenerateCode();
        if (deliver)
        {
            // Sent first, stored after (ADR 0120).
            await sender.SendAsync(row.Channel, tenant, row.PhoneE164, row.Email, code, row.Purpose, cancellationToken).ConfigureAwait(false);
        }

        db.PhoneVerifications.Add(PhoneVerificationRules.ReplaceCode(row, deliver ? code : PhoneVerificationRules.GenerateUnmatchableSecret(), clock.GetCurrentInstant()));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Another code for {VerificationId} ({Purpose}) of tenant {TenantId} by {Channel}; handed to a provider: {Sent}", row.Id, row.Purpose, row.TenantId, row.Channel, deliver);
        return CodeAgainOutcome.Sent;
    }

    public async Task<PhoneVerificationOutcome> CheckAsync(PhoneVerification row, string? code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!await LockAsync(row, cancellationToken).ConfigureAwait(false))
        {
            return PhoneVerificationOutcome.Expired;
        }

        var now = clock.GetCurrentInstant();
        var earlier = await CodesOf(row)
            .Where(v => v.Id != row.Id && v.ExpiresAt > now)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return PhoneVerificationRules.Verify(row, code, now, earlier);
    }

    /// <summary>The attempt itself and the rows of its earlier codes.</summary>
    private IQueryable<PhoneVerification> CodesOf(PhoneVerification row)
        => db.PhoneVerifications.AsNoTracking().Where(v => v.PhoneE164 == row.PhoneE164 && v.CodeSalt == row.CodeSalt);

    private async Task<bool> IsLimitReachedAsync(PhoneVerification row, CancellationToken cancellationToken)
        => await db.PhoneVerifications.CodesSentTo(row.Channel, row.PhoneE164, row.Email, clock.GetCurrentInstant()).CountAsync(cancellationToken).ConfigureAwait(false)
            >= PhoneVerificationRules.MaxCodesPerPhone;

    /// <summary>Waits for whoever else is at this row, then reads it as they left it. False when it is gone.</summary>
    private async Task<bool> LockAsync(PhoneVerification row, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM salon.phone_verifications WHERE id = {row.Id} FOR UPDATE", cancellationToken).ConfigureAwait(false);
        await db.Entry(row).ReloadAsync(cancellationToken).ConfigureAwait(false);
        return db.Entry(row).State != EntityState.Detached;
    }
}