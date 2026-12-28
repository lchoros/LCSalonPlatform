using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NodaTime;

namespace Salon.Core.Booking;

/// <summary>
/// The pure rules of an SMS verification code (ADR 0014): six digits from a cryptographic generator, a per-row salt, a
/// SHA-256 hash that is compared in constant time, ten minutes of life, five wrong attempts. No clock, no database: callers
/// pass <c>now</c>. The code itself exists only in the caller's memory and in the SMS.
/// </summary>
public static class PhoneVerificationRules
{
    public const int CodeLength = 6;
    public const int MaxAttempts = 5;
    public const int SaltBytes = 16;

    /// <summary>At most this many codes per phone number inside <see cref="CodeRateWindow"/>.</summary>
    public const int MaxCodesPerPhone = 3;

    private const int CodeSpace = 1_000_000;

    public static Duration Lifetime { get; } = Duration.FromMinutes(10);

    public static Duration CodeRateWindow { get; } = Duration.FromHours(1);

    /// <summary>How long after one code the next may be asked for with "Send again" (ADR 0166).</summary>
    public static Duration SendAgainWait { get; } = Duration.FromMinutes(1);

    /// <summary>How long a row is kept after it was created before the clean-up task deletes it (ADR 0017): a day, well past its life.</summary>
    public static Duration DefaultRetention { get; } = Duration.FromHours(24);

    /// <summary>
    /// Rows created before this instant may be deleted, whatever their state: after <paramref name="retention"/> a row is
    /// spent, dead or expired anyway. The retention must be at least <see cref="Lifetime"/> so a code still in play is never removed.
    /// </summary>
    public static Instant RetentionCutOff(Instant now, Duration retention)
    {
        if (retention < Lifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(retention), retention, $"The retention must be at least the code lifetime ({Lifetime}).");
        }

        return now - retention;
    }

    public static bool IsPastRetention(PhoneVerification verification, Instant now, Duration retention)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return verification.CreatedAt < RetentionCutOff(now, retention);
    }

    /// <summary>A uniformly random code "000000"–"999999".</summary>
    public static string GenerateCode()
        => RandomNumberGenerator.GetInt32(CodeSpace).ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>Base64 of <see cref="SaltBytes"/> random bytes.</summary>
    public static string GenerateSalt()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(SaltBytes));

    /// <summary>Base64 SHA-256 of <c>"{salt}:{code}"</c>.</summary>
    public static string Hash(string salt, string code)
    {
        ArgumentException.ThrowIfNullOrEmpty(salt);
        ArgumentException.ThrowIfNullOrEmpty(code);
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{code}")));
    }

    /// <summary>Exactly <see cref="CodeLength"/> ASCII digits; spaces around and between groups are tolerated.</summary>
    public static bool TryNormaliseCode(string? raw, out string code)
    {
        code = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var compact = new string(raw.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (compact.Length != CodeLength || !compact.All(char.IsAsciiDigit))
        {
            return false;
        }

        code = compact;
        return true;
    }

    /// <summary>
    /// The service a booking or waitlist row carries. Those rows always have one (the database says so); a row that only
    /// proves a number (ADR 0083) has none and must never be read as a booking.
    /// </summary>
    public static Guid ServiceOf(PhoneVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return verification.ServiceId
            ?? throw new InvalidOperationException($"Verification {verification.Id} ({verification.Purpose}) carries no service.");
    }

    /// <summary>
    /// What is hashed instead of a code on a row nobody may ever prove (ADR 0083: a number the salon does not know).
    /// It is never six digits, so <see cref="Verify"/> cannot match it, yet the row costs and counts like a real one.
    /// </summary>
    public static string GenerateUnmatchableSecret() => GenerateSalt();

    public static bool IsDead(PhoneVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return verification.Attempts >= MaxAttempts;
    }

    public static bool IsExpired(PhoneVerification verification, Instant now)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return now >= verification.ExpiresAt;
    }

    /// <summary>
    /// Whether a right code still stands for its contact <paramref name="within"/> after it was entered (ADR 0159). A row
    /// whose attempts are used up proves nothing any more: that is how a proof is spent.
    /// </summary>
    public static bool StillProves(PhoneVerification verification, Instant now, Duration within)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return verification.VerifiedAt is { } verifiedAt && now < verifiedAt + within && !IsDead(verification);
    }

    /// <summary>
    /// The contact of this row was proven by somebody we trust with it, not by a code (ADR 0163: Google, for its own
    /// mailboxes). From here on the row proves as much as one whose code was entered.
    /// </summary>
    public static void ProveWithoutCode(PhoneVerification verification, Instant now)
    {
        ArgumentNullException.ThrowIfNull(verification);
        verification.VerifiedAt = now;
    }

    /// <summary>
    /// Whether this attempt may have another code (ADR 0166). An expired one may; one that was proven, or used up its wrong
    /// tries, may not: a new code must never buy new tries.
    /// </summary>
    public static bool CanSendAgain(PhoneVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return verification.VerifiedAt is null && !IsDead(verification);
    }

    /// <summary>What is left of <see cref="SendAgainWait"/>; zero when a code may go now.</summary>
    public static Duration WaitToSendAgain(PhoneVerification verification, Instant now)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return Duration.Max(Duration.Zero, verification.CreatedAt + SendAgainWait - now);
    }

    /// <summary>
    /// Gives the attempt a new code and a new life, and keeps its wrong tries (ADR 0166). The answer is a row for the code
    /// it had: it counts towards the hourly limit, can never be proven itself, and shares the salt, which is how
    /// <see cref="Verify"/> knows it as an earlier code of this attempt.
    /// </summary>
    public static PhoneVerification ReplaceCode(PhoneVerification verification, string code, Instant now)
    {
        ArgumentNullException.ThrowIfNull(verification);
        var earlier = new PhoneVerification
        {
            TenantId = verification.TenantId,
            Purpose = verification.Purpose,
            Channel = verification.Channel,
            PhoneE164 = verification.PhoneE164,
            Email = verification.Email,
            ServiceId = verification.ServiceId,
            AppointmentId = verification.AppointmentId,
            CodeSalt = verification.CodeSalt,
            CodeHash = verification.CodeHash,
            Start = verification.Start,
            FirstName = string.Empty,
            LastName = string.Empty,
            CreatedAt = verification.CreatedAt,
            ExpiresAt = verification.ExpiresAt,
            Attempts = MaxAttempts,
        };
        verification.CodeHash = Hash(verification.CodeSalt, code);
        verification.CreatedAt = now;
        verification.ExpiresAt = now + Lifetime;
        return earlier;
    }

    public static int AttemptsLeft(PhoneVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return Math.Max(0, MaxAttempts - verification.Attempts);
    }

    /// <summary>
    /// Checks <paramref name="code"/> against the row. A wrong code counts an attempt (the caller persists the row); the
    /// right one stamps <see cref="PhoneVerification.VerifiedAt"/>. A spent, dead or expired row never verifies, whatever
    /// the code, and counts nothing. A code in <paramref name="earlier"/> is as good as the newest while it is valid
    /// (ADR 0166): it went to the same contact for the same thing.
    /// </summary>
    public static PhoneVerificationOutcome Verify(PhoneVerification verification, string? code, Instant now, IReadOnlyCollection<PhoneVerification>? earlier = null)
    {
        ArgumentNullException.ThrowIfNull(verification);

        if (verification.VerifiedAt is not null)
        {
            return PhoneVerificationOutcome.AlreadyVerified;
        }

        if (IsDead(verification))
        {
            return PhoneVerificationOutcome.TooManyAttempts;
        }

        if (IsExpired(verification, now))
        {
            return PhoneVerificationOutcome.Expired;
        }

        if (!TryNormaliseCode(code, out var normalised))
        {
            verification.Attempts++;
            return IsDead(verification) ? PhoneVerificationOutcome.TooManyAttempts : PhoneVerificationOutcome.WrongCode;
        }

        var actual = Convert.FromBase64String(Hash(verification.CodeSalt, normalised));
        var valid = (earlier ?? []).Where(e => e.CodeSalt == verification.CodeSalt && !IsExpired(e, now)).Append(verification);
        if (!valid.Any(v => CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(v.CodeHash), actual)))
        {
            verification.Attempts++;
            return IsDead(verification) ? PhoneVerificationOutcome.TooManyAttempts : PhoneVerificationOutcome.WrongCode;
        }

        verification.VerifiedAt = now;
        return PhoneVerificationOutcome.Verified;
    }
}

public enum PhoneVerificationOutcome
{
    Verified = 1,
    WrongCode = 2,
    Expired = 3,
    TooManyAttempts = 4,
    AlreadyVerified = 5,
}