using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>The host as a salon has it by default (ADR 0140): the text-code sign-in closed, so clients sign in by email.</summary>
public sealed class EmailSignInAppFixture : KestrelAppFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextSignIn"] = "false" }));
    }
}
