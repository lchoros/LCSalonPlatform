using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>The host with an example operator in its settings, so the platform's legal pages exist (ADR 0174).</summary>
public sealed class OperatorAppFixture : KestrelAppFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Operator:Name"] = "Example Operator Ltd",
            ["Operator:Email"] = "privacy@operator.example",
            ["Operator:PostalAddress"] = "1 Example Street, Exampleton",
        }));
    }
}