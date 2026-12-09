using Salon.Core.Cqrs;
using Salon.Services.Appointments;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// The desk lets go of a time kept for a waiting client from the calendar (ADR 0126), as it does from the day list and
/// the waitlist (ADR 0065): the time is on the booking pages again and nobody else is told. False when the salon has no
/// such offer still standing.
/// </summary>
/// <param name="ByUserId">The login that lets it go; set by the controller, never from the form.</param>
public sealed record ReleaseKeptTimeCommand(Guid OfferId, Guid? ByUserId) : ICommand<bool>;

/// <summary>Hands the release to <see cref="IWaitlistOfferService"/>, which owns the offer; nothing is decided in the slice.</summary>
public sealed class ReleaseKeptTimeHandler(IWaitlistOfferService offers) : IRequestHandler<ReleaseKeptTimeCommand, bool>
{
    public Task<bool> HandleAsync(ReleaseKeptTimeCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return offers.ReleaseAsync(request.OfferId, request.ByUserId, cancellationToken);
    }
}