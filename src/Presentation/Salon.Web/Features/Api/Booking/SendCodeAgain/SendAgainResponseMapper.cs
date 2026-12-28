using Salon.Api.Contracts.Booking;
using Salon.Services.Booking;
using Salon.Web.Framework.Api;

namespace Salon.Web.Features.Api.Booking.SendCodeAgain;

/// <summary>What came of "Send again" as the API's words (<see cref="SendAgainOutcomes"/>).</summary>
public static class SendAgainResponseMapper
{
    /// <param name="again">What the attempt may still have; null when nothing.</param>
    /// <param name="appointmentId">The visit the attempt has booked, if it has.</param>
    public static SendAgainResponse ToResponse(CodeAgainOutcome outcome, CodeAgain? again, Guid? appointmentId)
    {
        if (appointmentId is not null)
        {
            return new SendAgainResponse(SendAgainOutcomes.Booked, AppointmentId: appointmentId);
        }

        if (again is null || outcome == CodeAgainOutcome.NotPossible)
        {
            return new SendAgainResponse(SendAgainOutcomes.Ended);
        }

        var expiresAt = ApiFormat.FormatInstant(again.ExpiresAt);
        return outcome switch
        {
            CodeAgainOutcome.Sent => new SendAgainResponse(SendAgainOutcomes.Sent, again.IsLimitReached ? null : again.WaitSeconds, expiresAt),
            CodeAgainOutcome.TooSoon => new SendAgainResponse(SendAgainOutcomes.TooSoon, again.WaitSeconds, expiresAt),
            CodeAgainOutcome.LimitReached => new SendAgainResponse(SendAgainOutcomes.LimitReached, null, expiresAt),
            _ => throw new InvalidOperationException($"Unexpected outcome of sending a code again: {outcome}."),
        };
    }
}