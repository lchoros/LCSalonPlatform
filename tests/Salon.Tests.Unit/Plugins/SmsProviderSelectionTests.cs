using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Salon.Core.Messaging;
using Salon.Plugin.Sms.Log;
using Salon.Plugin.Sms.Twilio;
using Salon.Services.Messaging;

namespace Salon.Tests.Unit.Plugins;

/// <summary>
/// One setting picks the text provider (ADR 0142): every installed SMS plugin waits under its own name, and
/// <c>Sms:Provider</c> says which one the app sends through. Nothing else in the app knows which it is.
/// </summary>
public class SmsProviderSelectionTests
{
    [Fact]
    public void Without_a_choice_texts_go_to_the_log_provider_as_before()
    {
        using var services = Host([]);

        services.GetRequiredService<ISmsSender>().ShouldBeOfType<LogSmsProvider>();
    }

    [Fact]
    public void Naming_twilio_sends_through_twilio()
    {
        using var services = Host(new() { ["Sms:Provider"] = "Sms.Twilio" });

        services.GetRequiredService<ISmsSender>().ShouldBeOfType<TwilioSmsSender>();
    }

    [Fact]
    public void A_provider_that_is_not_installed_is_named_in_the_error()
    {
        using var services = Host(new() { ["Sms:Provider"] = "Sms.Pigeon" });

        var error = Should.Throw<InvalidOperationException>(() => services.GetRequiredService<ISmsSender>());

        error.Message.ShouldContain("Sms:Provider");
        error.Message.ShouldContain("Sms.Pigeon");
    }

    private static ServiceProvider Host(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddLogging();
        services.AddSingleton(Substitute.For<IEmailSender>());
        services.AddSmsProviderSelection();
        services.AddLogSmsProvider();
        services.AddTwilioSms();
        return services.BuildServiceProvider();
    }
}
