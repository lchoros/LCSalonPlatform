using Salon.Api.Contracts.Booking;
using Salon.Services.Booking;

namespace Salon.Web.Features.Api.Booking.VerifyCode;

/// <summary>The outcomes of a code as the API's words (<see cref="VerifyOutcomes"/>).</summary>
public static class VerifyResponseMapper
{
    /// <summary>The word for an outcome; null for <see cref="PublicBookingVerificationOutcome.NotFound"/>, which is a 404.</summary>
    public static string? Outcome(PublicBookingVerificationOutcome outcome) => outcome switch
    {
        PublicBookingVerificationOutcome.Booked => VerifyOutcomes.Booked,
        PublicBookingVerificationOutcome.WrongCode => VerifyOutcomes.WrongCode,
        PublicBookingVerificationOutcome.Expired => VerifyOutcomes.Expired,
        PublicBookingVerificationOutcome.TooManyAttempts => VerifyOutcomes.TooManyAttempts,
        PublicBookingVerificationOutcome.SlotTaken => VerifyOutcomes.SlotTaken,
        // The contract has no word of its own for it (ADR 0135): "pick another time" is what the app must do either way.
        PublicBookingVerificationOutcome.AlreadyBooked => VerifyOutcomes.SlotTaken,
        // Nor for this (ADR 0149); the app refuses the booking, and learns to say why with its own email step.
        PublicBookingVerificationOutcome.TooManyUpcoming => VerifyOutcomes.SlotTaken,
        // Nor for this: a service or a person switched off meanwhile. The app goes back to the times, which are asked for afresh.
        PublicBookingVerificationOutcome.NoLongerBookable => VerifyOutcomes.SlotTaken,
        PublicBookingVerificationOutcome.NotFound => null,
        // ConfirmDeposit (ADR 0170) is only answered to a caller that asked for it, and the app has no step for it.
        _ => throw new InvalidOperationException($"Unexpected verification outcome {outcome}."),
    };
}