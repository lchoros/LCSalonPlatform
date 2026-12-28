namespace Salon.Web.Framework.Booking;

/// <summary>
/// Host-level anti-abuse limits of the public booking flow (section "PublicBooking", ADR 0014). The per-phone limit
/// (three codes an hour) is a domain rule in <c>PhoneVerificationRules</c>, not configuration; these are the per-address
/// limits the framework rate limiter enforces before the action runs. Tests raise them for the shared host.
/// </summary>
public sealed class PublicBookingOptions
{
    public const string SectionName = "PublicBooking";

    /// <summary>Details POSTs (each may send one SMS) per remote address.</summary>
    public FixedWindowLimit SmsCodeRateLimit { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromHours(1) };

    /// <summary>Code attempts per remote address.</summary>
    public FixedWindowLimit CodeVerifyRateLimit { get; set; } = new() { PermitLimit = 20, Window = TimeSpan.FromHours(1) };

    /// <summary>
    /// Password-page POSTs per remote address (ADR 0159). Most send nothing and many are typing mistakes, so they do not
    /// count as codes; one with a mobile of another card sends a text, so there is a limit.
    /// </summary>
    public FixedWindowLimit AccountFormRateLimit { get; set; } = new() { PermitLimit = 30, Window = TimeSpan.FromHours(1) };

    /// <summary>Pay-step requests per remote address (ADR 0082); each opens a session at the payment gateway.</summary>
    public FixedWindowLimit DepositPayRateLimit { get; set; } = new() { PermitLimit = 20, Window = TimeSpan.FromHours(1) };

    /// <summary>
    /// How long a <c>phone_verifications</c> row is kept after it was created before <see cref="PhoneVerificationCleanupTask"/>
    /// deletes it (ADR 0017). Never less than the code lifetime; a day by default.
    /// </summary>
    public TimeSpan VerificationRetention { get; set; } = TimeSpan.FromHours(24);
}

/// <summary>A fixed window per remote address.</summary>
public sealed class FixedWindowLimit
{
    public int PermitLimit { get; set; }

    public TimeSpan Window { get; set; }
}