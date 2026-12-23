using Salon.Core.Messaging;

namespace Salon.Services.ClientPortal;

/// <summary>
/// A client's personal link to "My bookings" (ADR 0113). The secret leaves this service only inside the address it
/// returns or the email it sends, and is never logged; the table holds its hash. Nothing here works while
/// <see cref="IClientPortalAvailability.IsOn"/> is false. Everything reads through the tenant filter, so another
/// salon's links and cards do not exist here.
/// </summary>
public interface IClientAccessLinkService
{
    /// <summary>
    /// A new link for a message about a visit: the full address for an email, the short one for a text. Null, and
    /// nothing stored, when the feature is off or the card cannot sign in (no number, erased, merged away, not here).
    /// </summary>
    Task<string?> IssueForMessageAsync(Guid clientId, MessageChannel channel, CancellationToken cancellationToken = default);

    /// <summary>
    /// Emails a new link to the client whose email address or mobile number was typed, when this salon knows one, the
    /// card has an email address and a number, emails are on, and the client has not asked
    /// <see cref="Core.Clients.ClientAccessLinkRules.MaxAskedPerWindow"/> times within the hour. It answers nothing,
    /// so the caller can say only one thing, whoever typed what. A <paramref name="returnPath"/>, already held to the
    /// booking flow by the caller, is where the link leads after signing in (ADR 0140).
    /// </summary>
    Task RequestAsync(string? emailOrPhone, string? returnPath = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The card a link signs in as, after stamping its use; null for a link that does not open, for whatever reason:
    /// unknown, of another salon, expired, taken back, or a card that can no longer sign in.
    /// </summary>
    Task<Guid?> OpenAsync(string? token, CancellationToken cancellationToken = default);
}