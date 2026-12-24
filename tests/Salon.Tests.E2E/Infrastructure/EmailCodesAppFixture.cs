using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>The host as a salon has it by default (ADR 0149): no text codes, so every code goes by email.</summary>
public sealed class EmailCodesAppFixture : KestrelAppFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextCodes"] = "false" }));
    }
}