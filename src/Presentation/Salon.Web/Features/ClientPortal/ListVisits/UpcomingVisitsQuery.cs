using NodaTime;
using Salon.Core.Cqrs;
using Salon.Services.ClientPortal;
using Salon.Services.Payments;

namespace Salon.Web.Features.ClientPortal.ListVisits;

/// <summary>
/// The visits still ahead of the signed-in client (ADR 0083); null when their session no longer stands. A query: no
/// transaction, tenant required, and every row comes through the tenant filter.
/// </summary>
/// <param name="ClientId">The card the session hangs on, from the client's own cookie.</param>
/// <param name="SignedInAt">When the code was entered; a card changed since then ends the session.</param>
public sealed record UpcomingVisitsQuery(Guid ClientId, Instant SignedInAt) : IQuery<IReadOnlyList<ClientPortalVisit>?>;

public sealed class UpcomingVisitsHandler(IClientPortalService portal) : IRequestHandler<UpcomingVisitsQuery, IReadOnlyList<ClientPortalVisit>?>
{
    public Task<IReadOnlyList<ClientPortalVisit>?> HandleAsync(UpcomingVisitsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return portal.GetUpcomingVisitsAsync(request.ClientId, request.SignedInAt, cancellationToken);
    }
}

/// <summary>
/// The visits of the last year that have begun, newest first (ADR 0113); null when the session no longer stands. A
/// query, like the one above.
/// </summary>
public sealed record PastVisitsQuery(Guid ClientId, Instant SignedInAt) : IQuery<IReadOnlyList<ClientPortalPastVisit>?>;

public sealed class PastVisitsHandler(IClientPortalService portal) : IRequestHandler<PastVisitsQuery, IReadOnlyList<ClientPortalPastVisit>?>
{
    public Task<IReadOnlyList<ClientPortalPastVisit>?> HandleAsync(PastVisitsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return portal.GetPastVisitsAsync(request.ClientId, request.SignedInAt, cancellationToken);
    }
}

/// <summary>What became of the money paid for cancelled visits (ADR 0173); null when the session no longer stands.</summary>
public sealed record CancelledVisitMoneyQuery(Guid ClientId, Instant SignedInAt) : IQuery<IReadOnlyList<CancelledVisitMoney>?>;

public sealed class CancelledVisitMoneyHandler(IClientPortalService portal) : IRequestHandler<CancelledVisitMoneyQuery, IReadOnlyList<CancelledVisitMoney>?>
{
    public Task<IReadOnlyList<CancelledVisitMoney>?> HandleAsync(CancelledVisitMoneyQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return portal.GetCancelledVisitMoneyAsync(request.ClientId, request.SignedInAt, cancellationToken);
    }
}