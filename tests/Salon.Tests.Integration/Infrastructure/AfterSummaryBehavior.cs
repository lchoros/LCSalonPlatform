using Salon.Core.Cqrs;
using Salon.Web.Framework.Booking.Details;

namespace Salon.Tests.Integration.Infrastructure;

/// <summary>
/// Something the salon does in the moment between the check of the visit and the booking itself: registered on a test's
/// own host, it runs <see cref="Then"/> once, straight after the last step's <see cref="BookingSummaryQuery"/> has answered.
/// </summary>
public sealed class AfterSummaryBehavior : IPipelineBehavior<BookingSummaryQuery, BookingSummary?>
{
    public Func<Task>? Then { get; set; }

    public async Task<BookingSummary?> HandleAsync(BookingSummaryQuery request, RequestHandlerDelegate<BookingSummary?> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        var summary = await next();
        if (Then is { } then)
        {
            Then = null;
            await then();
        }

        return summary;
    }
}