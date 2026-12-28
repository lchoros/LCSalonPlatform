using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>The host with client passwords on (ADR 0159), beside "Get started" and codes by email.</summary>
public sealed class ClientPasswordsAppFixture : KestrelAppFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Features:TextCodes"] = "false",
            ["Features:GetStarted"] = "true",
            ["Features:ClientPasswords"] = "true",
        }));
    }
}