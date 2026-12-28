namespace Salon.Mobile.Core.Booking;

/// <summary>How a code goes, as the server names it (ADR 0149): <c>BookingTerms.CodeSentBy</c> and <c>StartBookingResponse.CodeSentBy</c>.</summary>
public static class CodeSentBy
{
    public const string Sms = "sms";
    public const string Email = "email";
}