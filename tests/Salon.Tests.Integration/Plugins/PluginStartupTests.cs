using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Services.Messaging;
using Salon.Tests.Integration.Infrastructure;
using Salon.Web.Framework.Plugins;

namespace Salon.Tests.Integration.Plugins;

[Collection(SharedDatabase.Name)]
public class PluginStartupTests(SalonWebApplicationFactory factory)
{
    [Fact]
    public void Host_loads_the_phase_1_plugins_with_descriptors()
    {
        // The Stripe plugin is always loaded and does nothing until its flag is on (ADR 0082); Twilio is always loaded and
        // sends nothing until Sms:Provider names it (ADR 0142).
        var manager = factory.Services.GetRequiredService<IPluginManager>();

        manager.Plugins.Select(p => p.Descriptor.SystemName).Order().ShouldBe(["Import.Csv", "Payments.Manual", "Payments.Stripe", "Sms.Log", "Sms.Twilio"]);
        factory.Services.GetRequiredService<IOptions<SmsProviderOptions>>().Value.Provider.ShouldBe("Sms.Log", "no real text leaves the app unless the settings say so");
        manager.Plugins.ShouldAllBe(p => p.Descriptor.Version == "0.1.0");
    }
}