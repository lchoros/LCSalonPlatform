using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Booking;
using Salon.Core.Clients;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Booking;
using Salon.Services.Clients;
using Salon.Services.Identity;
using Salon.Services.Tenancy;

namespace Salon.Services.ClientPortal;

/// <summary>
/// Making an account and "Forgot password?" (ADR 0159), which are one thing: a code proves the email address, then a
/// password is chosen for the card that holds it, or for a new card. An address that Google proves (ADR 0163) goes the
/// same way without the code and without the password. The codes are those of a booking (ADR 0014,
/// ADR 0149). Nothing before the right code depends on whether the address is known here.
/// </summary>
public interface IClientPasswordService
{
    /// <summary>
    /// Emails a code and answers with the id of its row, whoever the address belongs to. Throws
    /// <see cref="ArgumentException"/> for something that is no address, <see cref="PhoneVerificationRateLimitedException"/>
    /// and <see cref="VerificationCodeNotSentException"/> as a booking does.
    /// </summary>
    Task<Guid> RequestCodeAsync(string? email, CancellationToken cancellationToken = default);

    /// <summary>What a code page shows; null when the id is not such a code of this salon.</summary>
    Task<PendingAccountCode?> FindCodeAsync(Guid id, CodeChannel channel, CancellationToken cancellationToken = default);

    /// <summary>Checks a code. A right one is worth <see cref="ClientPasswordRules.ProofLifetime"/>.</summary>
    Task<AccountCodeCheck> VerifyAsync(Guid id, CodeChannel channel, string? code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes an address that somebody else has proven already (ADR 0163). A card that holds it and can be signed in is
    /// the answer; with none, the answer is a proof as good as a right code, for the page that asks the rest. The names
    /// are only suggested there. Throws <see cref="ArgumentException"/> for something that is no address.
    /// </summary>
    Task<AcceptedAddress> AcceptAsync(string? email, string? firstName, string? lastName, CancellationToken cancellationToken = default);

    /// <summary>What to ask the person who proved the address; null when the proof is spent or too old.</summary>
    Task<ClientPasswordForm?> FindFormAsync(ClientAccountProof proof, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the password, unless the number typed is on another card: that one is texted a code first. Every other
    /// device is signed out, the personal links stop, a lock is lifted and the proof is spent. Where there was a password
    /// before, an email tells its owner. Without a password the card is found or made in the same way and nothing else
    /// happens: a password that exists stays, and so do the other devices.
    /// </summary>
    Task<ClientPasswordResult> SetAsync(ClientAccountProof proof, ClientPasswordChoice choice, CancellationToken cancellationToken = default);
}

/// <summary>The codes a visitor has entered, by the ids of their rows: the address, and the number when that was needed too.</summary>
/// <param name="WithoutPassword">Google proved the address (ADR 0163): no password is asked for.</param>
public sealed record ClientAccountProof(Guid EmailCodeId, Guid? TextCodeId = null, bool WithoutPassword = false);

/// <param name="ClientId">The card to sign in; null when something has to be asked first.</param>
/// <param name="ProofId">The row that proves the address meanwhile; null when there is a card.</param>
public sealed record AcceptedAddress(Guid? ClientId, Guid? ProofId);

public sealed record PendingAccountCode(string MaskedContact, bool IsUsable);

/// <param name="Outcome">Null when the id is not such a code of this salon.</param>
public sealed record AccountCodeCheck(PhoneVerificationOutcome? Outcome, int AttemptsLeft = 0);

/// <param name="Email">The proven address, in full: only the person who proved it sees this.</param>
/// <param name="CardName">Whose card the address is on; null when it is on none.</param>
/// <param name="AsksName">No card holds the address: the name is asked, and the number.</param>
/// <param name="AsksPhone">The card has no number, or there is no card (ADR 0102).</param>
/// <param name="FirstName">What to fill in when the name is asked; empty when nobody told us.</param>
public sealed record ClientPasswordForm(string Email, string? CardName, bool AsksName, bool AsksPhone, string FirstName = "", string LastName = "")
{
    /// <summary>Keeps the address and the name out of any log line that prints the record.</summary>
    public override string ToString() => nameof(ClientPasswordForm);
}

/// <summary>What was typed; no password for a client who signs in with Google. The name and the number are read only when the form asks for them.</summary>
public sealed record ClientPasswordChoice(string? Password = null, string? FirstName = null, string? LastName = null, string? Phone = null)
{
    /// <summary>Keeps the password and the person out of any log line that prints the record.</summary>
    public override string ToString() => nameof(ClientPasswordChoice);
}

public enum ClientPasswordOutcome
{
    Saved = 1,

    /// <summary>The proof is spent or too old: the address is asked for again.</summary>
    ProofGone = 2,

    /// <summary>The number is on another card: a code went to it by text.</summary>
    TextCodeSent = 3,

    /// <summary>Both were proven, but the salon has the number and the address on different cards: only the salon can join them.</summary>
    DifferentCards = 4,
}

/// <param name="ClientId">The card to sign in; set only when saved.</param>
/// <param name="TextCodeId">The code that went to the number; set only when one did.</param>
public sealed record ClientPasswordResult(ClientPasswordOutcome Outcome, Guid? ClientId = null, Guid? TextCodeId = null);

internal sealed class ClientPasswordService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IVerificationCodeSender codes,
    ICodeAttempts attempts,
    IOnlineClientCards cards,
    IClientPortalService portal,
    IPasswordHashing passwords,
    IClientPasswordChangedEmail changedEmail,
    IClock clock,
    ILogger<ClientPasswordService> logger) : IClientPasswordService
{
    public async Task<Guid> RequestCodeAsync(string? email, CancellationToken cancellationToken = default)
    {
        if (!EmailAddress.TryNormalise(email, out var address) || address is null)
        {
            throw new ArgumentException("An email address is required: the code is sent to it.", nameof(email));
        }

        return await SendCodeAsync(CodeChannel.Email, address, string.Empty, string.Empty, string.Empty, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PendingAccountCode?> FindCodeAsync(Guid id, CodeChannel channel, CancellationToken cancellationToken = default)
    {
        var row = await Rows(channel).AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null
            ? null
            : new PendingAccountCode(
                channel == CodeChannel.Text ? PhoneNumber.Mask(row.PhoneE164) : EmailAddress.Mask(row.Email!),
                row.VerifiedAt is null && !PhoneVerificationRules.IsDead(row) && !PhoneVerificationRules.IsExpired(row, clock.GetCurrentInstant()));
    }

    public async Task<AccountCodeCheck> VerifyAsync(Guid id, CodeChannel channel, string? code, CancellationToken cancellationToken = default)
    {
        var row = await Rows(channel).FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return new AccountCodeCheck(null);
        }

        var outcome = await attempts.CheckAsync(row, code, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Account code {VerificationId} checked for tenant {TenantId}: {Outcome}", row.Id, row.TenantId, outcome);
        return new AccountCodeCheck(outcome, PhoneVerificationRules.AttemptsLeft(row));
    }

    public async Task<AcceptedAddress> AcceptAsync(string? email, string? firstName, string? lastName, CancellationToken cancellationToken = default)
    {
        if (!EmailAddress.TryNormalise(email, out var address) || address is null)
        {
            throw new ArgumentException("An email address is required: it says whose card it is.", nameof(email));
        }

        var tenant = await TenantAsync(cancellationToken).ConfigureAwait(false);
        if (await HolderAsync(address, cancellationToken).ConfigureAwait(false) is { Phone: not null } holder)
        {
            return new AcceptedAddress(holder.Id, null);
        }

        // No code goes out, and none could ever match this row.
        ClientName.TryNormalise(firstName, out var first);
        ClientName.TryNormalise(lastName, out var last);
        var row = NewRow(tenant.Id, CodeChannel.Email, address, string.Empty, first ?? string.Empty, last ?? string.Empty, PhoneVerificationRules.GenerateUnmatchableSecret());
        PhoneVerificationRules.ProveWithoutCode(row, row.CreatedAt);
        db.PhoneVerifications.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new AcceptedAddress(null, row.Id);
    }

    public async Task<ClientPasswordForm?> FindFormAsync(ClientAccountProof proof, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proof);
        if (await ProvenAsync(proof.EmailCodeId, CodeChannel.Email, cancellationToken).ConfigureAwait(false) is not { Email: { } address } proven)
        {
            return null;
        }

        var holder = await HolderAsync(address, cancellationToken).ConfigureAwait(false);
        var phoneProven = await ProvenTextAsync(proof, address, cancellationToken).ConfigureAwait(false) is not null;
        return new ClientPasswordForm(address, holder?.FullName, holder is null && !phoneProven, holder?.Phone is null && !phoneProven, proven.FirstName, proven.LastName);
    }

    public async Task<ClientPasswordResult> SetAsync(ClientAccountProof proof, ClientPasswordChoice choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(choice);
        if (await ProvenAsync(proof.EmailCodeId, CodeChannel.Email, cancellationToken).ConfigureAwait(false) is not { Email: { } address })
        {
            return new ClientPasswordResult(ClientPasswordOutcome.ProofGone);
        }

        var holder = await HolderAsync(address, cancellationToken).ConfigureAwait(false);
        Guid cardId;
        if (holder?.Phone is not null)
        {
            cardId = holder.Id;
        }
        else if (await ProvenTextAsync(proof, address, cancellationToken).ConfigureAwait(false) is { } text)
        {
            if (await CardOfProvenNumberAsync(text, holder, cancellationToken).ConfigureAwait(false) is not { } card)
            {
                logger.LogInformation("Account refused in tenant {TenantId}: number and address are on different cards", text.TenantId);
                return new ClientPasswordResult(ClientPasswordOutcome.DifferentCards);
            }

            cardId = card;
        }
        else
        {
            var tenant = await TenantAsync(cancellationToken).ConfigureAwait(false);
            if (!PhoneNumber.TryNormalise(choice.Phone, tenant.Currency, out var phone) || phone is null)
            {
                throw new ArgumentException("A mobile number is required: a card without one cannot be signed in.", nameof(choice));
            }

            var firstName = holder?.FirstName ?? choice.FirstName ?? string.Empty;
            var lastName = holder?.LastName ?? choice.LastName ?? string.Empty;
            // The address was proven, the number was not: it never opens the card it is on (ADR 0149, ADR 0155).
            if (await db.Clients.AnyAsync(c => c.Phone == phone, cancellationToken).ConfigureAwait(false))
            {
                var sent = await SendCodeAsync(CodeChannel.Text, address, phone, firstName, lastName, cancellationToken).ConfigureAwait(false);
                return new ClientPasswordResult(ClientPasswordOutcome.TextCodeSent, TextCodeId: sent);
            }

            cardId = holder is not null
                ? await KeepNumberAsync(holder, phone, proven: false, cancellationToken).ConfigureAwait(false)
                : (await cards.FindOrCreateAsync(NewRow(tenant.Id, CodeChannel.Email, address, phone, firstName, lastName, PhoneVerificationRules.GenerateUnmatchableSecret()), cancellationToken).ConfigureAwait(false)).Id;
        }

        if (choice.Password is { } password)
        {
            await SaveAsync(cardId, password, address, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SpendAsync(db.PhoneVerifications.Where(v => v.Id == proof.EmailCodeId || v.Id == proof.TextCodeId), cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Account of client {ClientId} ready without a password", cardId);
        }

        return new ClientPasswordResult(ClientPasswordOutcome.Saved, cardId);
    }

    /// <summary>
    /// The card for a number and an address the same person has proven. A card the number was typed on by mistake gives it
    /// up (ADR 0155). One that is really theirs takes the address only when it has none and no other card holds it: the
    /// password goes with the address, and moving that between cards is for the salon to decide.
    /// </summary>
    private async Task<Guid?> CardOfProvenNumberAsync(PhoneVerification text, Client? holder, CancellationToken cancellationToken)
    {
        await cards.TakeOffMistypedNumberAsync(text, cancellationToken).ConfigureAwait(false);
        var carrier = await db.Clients.FirstOrDefaultAsync(c => c.Phone == text.PhoneE164, cancellationToken).ConfigureAwait(false);
        if (holder is not null)
        {
            return carrier is null ? await KeepNumberAsync(holder, text.PhoneE164, proven: true, cancellationToken).ConfigureAwait(false) : null;
        }

        if (carrier?.Email is not null)
        {
            return null;
        }

        var (id, _) = await cards.FindOrCreateAsync(text, cancellationToken).ConfigureAwait(false);
        if (carrier is not null)
        {
            carrier.Email = text.Email;
            carrier.UpdatedAt = clock.GetCurrentInstant();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return id;
    }

    private async Task<Guid> KeepNumberAsync(Client card, string phone, bool proven, CancellationToken cancellationToken)
    {
        card.Phone = phone;
        card.PhoneUnproven = !proven;
        card.UpdatedAt = clock.GetCurrentInstant();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return card.Id;
    }

    private async Task SaveAsync(Guid clientId, string password, string address, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        var hash = passwords.Hash(password);
        var login = await db.ClientLogins.FirstOrDefaultAsync(l => l.ClientId == clientId, cancellationToken).ConfigureAwait(false);
        var changed = login is not null;
        if (login is null)
        {
            login = new ClientLogin { ClientId = clientId, PasswordHash = hash, CreatedAt = now };
            db.ClientLogins.Add(login);
        }

        login.PasswordHash = hash;
        login.FailedCount = 0;
        login.LockedOutUntil = null;
        login.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Every proof of this address is spent, not only the one used: somebody who read the inbox once cannot come back
        // with theirs and change the password again.
        await SpendAsync(db.PhoneVerifications.Where(v => v.Purpose == PhoneVerificationPurpose.ClientAccount && v.Email == address), cancellationToken).ConfigureAwait(false);
        // The sign-in of this device begins after this, so it is not cut off with the others.
        await portal.SignOutEverywhereAsync(clientId, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Password set for client {ClientId}", clientId);
        if (changed)
        {
            await changedEmail.SendAsync(await TenantAsync(cancellationToken).ConfigureAwait(false), clientId, address).ConfigureAwait(false);
        }
    }

    private static Task<int> SpendAsync(IQueryable<PhoneVerification> proofs, CancellationToken cancellationToken)
        => proofs.ExecuteUpdateAsync(s => s.SetProperty(v => v.Attempts, PhoneVerificationRules.MaxAttempts), cancellationToken);

    private async Task<Guid> SendCodeAsync(CodeChannel channel, string address, string phone, string firstName, string lastName, CancellationToken cancellationToken)
    {
        var tenant = await TenantAsync(cancellationToken).ConfigureAwait(false);
        var recent = await db.PhoneVerifications.CodesSentTo(channel, phone, address, clock.GetCurrentInstant()).CountAsync(cancellationToken).ConfigureAwait(false);
        if (recent >= PhoneVerificationRules.MaxCodesPerPhone)
        {
            logger.LogWarning("Account code by {Channel} refused for tenant {TenantId}: the contact already had {Count} codes in the last hour", channel, tenant.Id, recent);
            throw new PhoneVerificationRateLimitedException(channel);
        }

        var code = PhoneVerificationRules.GenerateCode();
        var row = NewRow(tenant.Id, channel, address, phone, firstName, lastName, code);
        // Sent first, stored after (ADR 0120).
        await codes.SendAsync(channel, tenant, phone, address, code, PhoneVerificationPurpose.ClientAccount, cancellationToken).ConfigureAwait(false);
        db.PhoneVerifications.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Account code {VerificationId} sent by {Channel} for tenant {TenantId}", row.Id, channel, tenant.Id);
        return row.Id;
    }

    private PhoneVerification NewRow(Guid tenantId, CodeChannel channel, string address, string phone, string firstName, string lastName, string code)
    {
        var now = clock.GetCurrentInstant();
        var salt = PhoneVerificationRules.GenerateSalt();
        return new PhoneVerification
        {
            TenantId = tenantId,
            Purpose = PhoneVerificationPurpose.ClientAccount,
            Channel = channel,
            PhoneE164 = phone,
            Email = address,
            CodeSalt = salt,
            CodeHash = PhoneVerificationRules.Hash(salt, code),
            // Nothing is being booked; the column holds the moment of asking.
            Start = now,
            FirstName = firstName,
            LastName = lastName,
            CreatedAt = now,
            ExpiresAt = now.Plus(PhoneVerificationRules.Lifetime),
        };
    }

    private async Task<PhoneVerification?> ProvenAsync(Guid id, CodeChannel channel, CancellationToken cancellationToken)
        => await Rows(channel).AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken).ConfigureAwait(false) is { } row
            && PhoneVerificationRules.StillProves(row, clock.GetCurrentInstant(), ClientPasswordRules.ProofLifetime)
            ? row
            : null;

    /// <summary>The text that proved a number, only when it was asked for with this very address.</summary>
    private async Task<PhoneVerification?> ProvenTextAsync(ClientAccountProof proof, string address, CancellationToken cancellationToken)
        => proof.TextCodeId is { } id && await ProvenAsync(id, CodeChannel.Text, cancellationToken).ConfigureAwait(false) is { } text && text.Email == address ? text : null;

    private Task<Client?> HolderAsync(string address, CancellationToken cancellationToken)
        => db.Clients.FirstOrDefaultAsync(c => c.Email == address && c.ErasedAt == null && c.MergedIntoClientId == null, cancellationToken);

    /// <summary>A code made for anything else, a booking above all, does not exist here.</summary>
    private IQueryable<PhoneVerification> Rows(CodeChannel channel)
        => db.PhoneVerifications.Where(v => v.Purpose == PhoneVerificationPurpose.ClientAccount && v.Channel == channel && v.Email != null);

    private async Task<TenantInfo> TenantAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("A client's account belongs to a salon, but no tenant is set in the current scope.");
        return await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
    }
}