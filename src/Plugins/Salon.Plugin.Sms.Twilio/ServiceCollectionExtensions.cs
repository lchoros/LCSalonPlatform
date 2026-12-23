using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Salon.Core.Messaging;
using Salon.Core.Plugins;

namespace Salon.Plugin.Sms.Twilio;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Installs Twilio as a text provider under <see cref="TwilioSmsSender.PluginSystemName"/> (ADR 0142). It sends
    /// nothing until <c>Sms:Provider</c> names it; section "Twilio" holds the account and its API key.
    /// </summary>
    public static IServiceCollection AddTwilioSms(this IServiceCollection services)
    {
        services.AddOptions<TwilioOptions>().BindConfiguration(TwilioOptions.SectionName);
        services.TryAddSingleton(_ => new TwilioHttp());
        services.AddSingleton<TwilioSmsSender>();
        services.AddKeyedSingleton<ISmsSender>(TwilioSmsSender.PluginSystemName, (sp, _) => sp.GetRequiredService<TwilioSmsSender>());
        services.AddSingleton<IPlugin>(sp => sp.GetRequiredService<TwilioSmsSender>());
        return services;
    }
}