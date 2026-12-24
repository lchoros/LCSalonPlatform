using NodaTime;
using Salon.Core.Cqrs;
using Salon.Services.Booking;

namespace Salon.Web.Features.Booking.EnterDetails;

/// <summary>
/// Whether a visit this browser booked is the one its client has come back to (ADR 0151): the same service at the same
/// time, with the same person where one was chosen, and still standing. A visit that was cancelled or moved is not, so
/// that time can be booked again. A query, through the tenant filter.
/// </summary>
/// <param name="AppointmentId">From the browser's own protected cookie, never from the address.</param>
/// <param name="StaffMemberId">Null for "anyone available": then whoever was picked is right.</param>
public sealed record StandingVisitQuery(Guid AppointmentId, Guid ServiceId, Guid? StaffMemberId, Instant Start) : IQuery<bool>;

public sealed class StandingVisitHandler(IPublicBookingService publicBooking) : IRequestHandler<StandingVisitQuery, bool>
{
    public async Task<bool> HandleAsync(StandingVisitQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var visit = await publicBooking.FindAsync(request.AppointmentId, cancellationToken);
        return visit is { IsActive: true }
            && visit.ServiceId == request.ServiceId
            && visit.Start == request.Start
            && (request.StaffMemberId is null || request.StaffMemberId == visit.StaffMemberId);
    }
}
