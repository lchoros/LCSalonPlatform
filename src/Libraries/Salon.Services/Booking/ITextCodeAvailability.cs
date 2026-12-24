namespace Salon.Services.Booking;

/// <summary>
/// Whether every verification code goes by text message (ADR 0149). The switch is the host's feature flag
/// (<c>Features:TextCodes</c>, off by default), which this layer cannot read; Salon.Web.Framework answers. While it is
/// off a code goes by email, and by text only for a number that is already on another client's card.
/// </summary>
public interface ITextCodeAvailability
{
    bool IsOn { get; }
}