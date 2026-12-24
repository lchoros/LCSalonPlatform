using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>The host with "Get started" on (ADR 0153): codes by email, and the address is asked for before the form.</summary>
public sealed class GetStartedAppFixture : KestrelAppFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Features:TextCodes"] = "false",
            ["Features:GetStarted"] = "true",
        }));
    }
}