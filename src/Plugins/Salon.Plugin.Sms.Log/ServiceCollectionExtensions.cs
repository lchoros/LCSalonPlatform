using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Messaging;
using Salon.Core.Plugins;

namespace Salon.Plugin.Sms.Log;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddLogSmsProvider(this IServiceCollection services)
    {
        services.AddOptions<SmsMirrorOptions>().BindConfiguration(SmsMirrorOptions.SectionName);
        services.AddSingleton<LogSmsProvider>();
        // Chosen by Sms:Provider, the default (ADR 0142).
        services.AddKeyedSingleton<ISmsSender>(LogSmsProvider.PluginSystemName, (sp, _) => sp.GetRequiredService<LogSmsProvider>());
        services.AddSingleton<IPlugin>(sp => sp.GetRequiredService<LogSmsProvider>());
        return services;
    }
}