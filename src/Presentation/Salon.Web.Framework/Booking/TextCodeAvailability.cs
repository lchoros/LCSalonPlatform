using Microsoft.Extensions.Options;
using Salon.Services.Booking;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Framework.Booking;

/// <summary>The host's answer to the service layer's question (ADR 0149): is <see cref="FeaturesOptions.TextCodes"/> on.</summary>
internal sealed class TextCodeAvailability(IOptionsMonitor<FeaturesOptions> features) : ITextCodeAvailability
{
    public bool IsOn => features.CurrentValue.TextCodes;
}