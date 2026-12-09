using Microsoft.Extensions.Options;
using Salon.Services.ClientPortal;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>The host's answer to the service layer's question (ADR 0113): is <see cref="FeaturesOptions.ClientPortal"/> on.</summary>
internal sealed class ClientPortalAvailability(IOptionsMonitor<FeaturesOptions> features) : IClientPortalAvailability
{
    public bool IsOn => features.CurrentValue.ClientPortal;
}