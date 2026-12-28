using System.Diagnostics.CodeAnalysis;

namespace Salon.Core.Messaging;

/// <summary>
/// Every message template key the platform knows, with its channels and allowed tokens (ADR 0008). Adding a key here
/// also needs both default texts under Salon.Services/MessageTemplates; an architecture test checks the parity.
/// An unknown key is a programming error, not data, so <see cref="Get"/> throws.
/// </summary>
public static class MessageTemplateCatalog
{
    public const string BookingConfirmation = "Booking.Confirmation";
    public const string BookingReminder = "Booking.Reminder";
    public const string BookingCancelled = "Booking.Cancelled";

    /// <summary>Sent when a visit gets a new time, by the client through their link or by the salon (ADR 0021).</summary>
    public const string BookingRescheduled = "Booking.Rescheduled";

    /// <summary>The SMS verification code sent before an online booking (ADR 0014). SMS only.</summary>
    public const string BookingCode = "Booking.Code";

    /// <summary>Sent to the first client waiting when a visit is cancelled and its time can be booked again (ADR 0056). SMS only.</summary>
    public const string WaitlistTimeFreed = "Waitlist.TimeFreed";

    /// <summary>
    /// Sent in place of <see cref="WaitlistTimeFreed"/> when the salon keeps the freed time for the client (ADR 0065): it
    /// says until when, and its link books the time with one tap. SMS only.
    /// </summary>
    public const string WaitlistTimeHeld = "Waitlist.TimeHeld";

    /// <summary>
    /// Sent when a client asks for their personal link on "My bookings" (ADR 0113). Email only: a link by text would
    /// cost the salon a text each time, which is what the link replaces.
    /// </summary>
    public const string ClientPortalLink = "ClientPortal.Link";

    /// <summary>The code that proves the address of a client who makes an account or chooses a new password (ADR 0159). Email only.</summary>
    public const string ClientPortalAccountCode = "ClientPortal.AccountCode";

    /// <summary>Tells a client that the password of their account was changed (ADR 0159). Email only, and it carries no link.</summary>
    public const string ClientPortalPasswordChanged = "ClientPortal.PasswordChanged";

    /// <summary>Tells a client that money for a cancelled visit was given back (ADR 0173). Email only.</summary>
    public const string MoneyBackGiven = "MoneyBack.Given";

    /// <summary>Tells a client that the salon keeps the money they asked for after a late cancellation (ADR 0173). Email only.</summary>
    public const string MoneyBackKept = "MoneyBack.Kept";

    /// <summary>The tag of what the salon wrote about its decision. Where it wrote nothing, its whole line goes.</summary>
    public const string SalonNoteToken = "SalonNote";

    /// <summary>
    /// The tag of a client's personal link to "My bookings" (ADR 0113). Where the client cannot have one (the feature
    /// is off, or the card has no number to sign in with) it renders nothing, and in an email its whole line goes.
    /// </summary>
    public const string MyBookingsUrlToken = "MyBookingsUrl";

    private static readonly MessageChannel[] SmsAndEmail = [MessageChannel.Sms, MessageChannel.Email];
    private static readonly MessageChannel[] SmsOnly = [MessageChannel.Sms];
    private static readonly MessageChannel[] EmailOnly = [MessageChannel.Email];

    private static readonly string[] BookingTokens = ["SalonName", "ClientFirstName", "ServiceName", "StaffName", "AppointmentStart"];

    private static readonly Dictionary<string, MessageTemplateDefinition> Definitions = new MessageTemplateDefinition[]
    {
        new(BookingConfirmation, SmsAndEmail, [.. BookingTokens, "CancelUrl", MyBookingsUrlToken]),
        new(BookingReminder, SmsAndEmail, [.. BookingTokens, "CancelUrl", MyBookingsUrlToken]),
        new(BookingCancelled, SmsAndEmail, [.. BookingTokens, "BookingUrl", MyBookingsUrlToken]),
        new(BookingRescheduled, SmsAndEmail, [.. BookingTokens, "CancelUrl", MyBookingsUrlToken]),
        new(BookingCode, SmsAndEmail, ["SalonName", "Code"]) { RequiredTokenNames = ["Code"] },
        new(WaitlistTimeFreed, SmsOnly, ["SalonName", "ClientFirstName", "ServiceName", "AppointmentStart", "BookingUrl"]),
        new(WaitlistTimeHeld, SmsOnly, ["SalonName", "ClientFirstName", "ServiceName", "AppointmentStart", "HeldUntil", "BookingUrl"]),
        new(ClientPortalLink, EmailOnly, ["SalonName", "ClientFirstName", MyBookingsUrlToken]) { RequiredTokenNames = [MyBookingsUrlToken] },
        new(ClientPortalAccountCode, EmailOnly, ["SalonName", "Code"]) { RequiredTokenNames = ["Code"] },
        new(ClientPortalPasswordChanged, EmailOnly, ["SalonName", "ClientFirstName"]),
        new(MoneyBackGiven, EmailOnly, [.. BookingTokens, "Amount", MyBookingsUrlToken]),
        new(MoneyBackKept, EmailOnly, [.. BookingTokens, "Amount", SalonNoteToken, MyBookingsUrlToken]),
    }.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static IReadOnlyList<MessageTemplateDefinition> All { get; } = [.. Definitions.Values];

    /// <summary>The definition for <paramref name="key"/> (case-sensitive).</summary>
    /// <exception cref="MessageTemplateNotFoundException">The key is not in the catalogue.</exception>
    public static MessageTemplateDefinition Get(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return TryGet(key, out var definition) ? definition : throw new MessageTemplateNotFoundException(key);
    }

    public static bool TryGet(string key, [MaybeNullWhen(false)] out MessageTemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Definitions.TryGetValue(key, out definition);
    }
}