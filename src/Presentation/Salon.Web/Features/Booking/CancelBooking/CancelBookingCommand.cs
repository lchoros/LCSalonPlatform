using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Services.Payments;

namespace Salon.Web.Features.Booking.CancelBooking;

/// <summary>The appointment behind a cancel link (ADR 0014); null for an unknown or malformed token. A query.</summary>
public sealed record CancelBookingQuery(string Token) : IQuery<PublicAppointment?>
{
    /// <summary>The token is a credential; it stays out of log lines.</summary>
    public override string ToString() => nameof(CancelBookingQuery);
}

/// <summary>Cancels by token as <see cref="Core.Appointments.AppointmentStatus.CancelledByClient"/>. Never throws for a client mistake: the outcome says what happened.</summary>
/// <param name="AskMoneyBack">The client asks for the money they paid (ADR 0173); it counts only when the cancellation is late.</param>
/// <param name="Reason">Why, in their own words.</param>
public sealed record CancelBookingCommand(string Token, bool AskMoneyBack = false, string? Reason = null) : ICommand<PublicCancellation>
{
    public override string ToString() => nameof(CancelBookingCommand);
}

public sealed class CancelBookingQueryHandler(IPublicBookingService publicBooking) : IRequestHandler<CancelBookingQuery, PublicAppointment?>
{
    public Task<PublicAppointment?> HandleAsync(CancelBookingQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return publicBooking.FindByTokenAsync(request.Token, cancellationToken);
    }
}

public sealed class CancelBookingHandler(IPublicBookingService publicBooking, IMoneyBackService moneyBack) : IRequestHandler<CancelBookingCommand, PublicCancellation>
{
    public async Task<PublicCancellation> HandleAsync(CancelBookingCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await publicBooking.CancelByTokenAsync(request.Token, cancellationToken);
        if (request.AskMoneyBack && result is { Outcome: PublicCancellationOutcome.Cancelled, Appointment: { } cancelled })
        {
            await moneyBack.AskAsync(cancelled.Id, request.Reason, cancellationToken);
        }

        return result;
    }
}