using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Core.Messaging;

namespace Salon.Services.Messaging;

/// <summary>
/// Which installed text provider the app sends through (ADR 0142), section "Sms": the <see cref="Core.Plugins.IPlugin.SystemName"/>
/// of an SMS plugin. Each plugin waits under its own name; nothing else in the app knows which one is chosen, so changing
/// provider is a setting, not a code change.
/// </summary>
public sealed class SmsProviderOptions
{
    public const string SectionName = "Sms";

    /// <summary>The log provider (ADR 0078): writes texts to the log and an email copy, sends nothing to a phone.</summary>
    public const string LogProvider = "Sms.Log";

    public string Provider { get; set; } = LogProvider;
}

public static class SmsProviderSelection
{
    /// <summary>
    /// Makes <see cref="ISmsSender"/> the provider <see cref="SmsProviderOptions.Provider"/> names, from those the SMS
    /// plugins registered under their names. A name no plugin has fails the first text with the setting named.
    /// </summary>
    public static IServiceCollection AddSmsProviderSelection(this IServiceCollection services)
    {
        services.AddOptions<SmsProviderOptions>().BindConfiguration(SmsProviderOptions.SectionName);
        services.AddSingleton<ISmsSender>(sp =>
        {
            var name = sp.GetRequiredService<IOptions<SmsProviderOptions>>().Value.Provider;
            return sp.GetKeyedService<ISmsSender>(name)
                ?? throw new InvalidOperationException($"{SmsProviderOptions.SectionName}:{nameof(SmsProviderOptions.Provider)} is \"{name}\", which is not an installed text provider.");
        });
        return services;
    }
}