namespace Salon.Services.ClientPortal;

/// <summary>
/// Whether a salon's clients have their own pages, "My bookings" (ADR 0083), in the request or job in scope. The switch
/// is the host's feature flag (<c>Features:ClientPortal</c>, off by default), which this layer cannot read; Salon.Web.Framework
/// answers, like it builds the public addresses (<see cref="Notifications.IPublicUrlBuilder"/>). While it is off no
/// personal link is made or opened (ADR 0113).
/// </summary>
public interface IClientPortalAvailability
{
    bool IsOn { get; }
}