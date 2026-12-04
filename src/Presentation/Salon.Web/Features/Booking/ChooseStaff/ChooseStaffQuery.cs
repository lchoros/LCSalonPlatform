using Salon.Core.Cqrs;
using Salon.Web.Framework.Booking.Times;

namespace Salon.Web.Features.Booking.ChooseStaff;

/// <summary>
/// The step between the service and the time (ADR 0104): who does each service of the visit and who could. The same
/// reading as the time page's (<see cref="IVisitLineReader"/>), without the days and times. A query: tenant required,
/// no transaction.
/// </summary>
/// <param name="ExtraStaff">The answer to "who with" for each further service, in order: a person's id, "any", or nothing yet (ADR 0096).</param>
public sealed record ChooseStaffQuery(Guid ServiceId, Guid? StaffMemberId, bool Anyone, IReadOnlyList<Guid> ExtraServiceIds, IReadOnlyList<string?> ExtraStaff) : IQuery<VisitLines?>;

public sealed class ChooseStaffHandler(IVisitLineReader visitLines) : IRequestHandler<ChooseStaffQuery, VisitLines?>
{
    public Task<VisitLines?> HandleAsync(ChooseStaffQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return visitLines.ReadAsync(request.ServiceId, request.StaffMemberId, request.Anyone, request.ExtraServiceIds, request.ExtraStaff, cancellationToken);
    }
}