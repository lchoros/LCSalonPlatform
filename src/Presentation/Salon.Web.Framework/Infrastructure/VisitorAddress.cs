using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace Salon.Web.Framework.Infrastructure;

/// <summary>
/// Who is really there when Cloudflare stands between the visitor and us (ADR 0164). Every connection then comes from
/// Cloudflare, and the limits per network address would count all visitors as one.
/// </summary>
public static class VisitorAddress
{
    /// <summary>The one address Cloudflare saw. Not X-Forwarded-For, which keeps whatever the visitor put there.</summary>
    private const string Header = "CF-Connecting-IP";

    /// <summary>Cloudflare's own addresses, https://www.cloudflare.com/ips-v4 and /ips-v6, read on 2026-12-28.</summary>
    private static readonly string[] Cloudflare =
    [
        "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18",
        "108.162.192.0/18", "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17",
        "162.158.0.0/15", "104.16.0.0/13", "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
        "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32",
        "2a06:98c0::/29", "2c0f:f248::/32",
    ];

    /// <summary>
    /// Takes the visitor's address from the header, only when the connection itself comes from Cloudflare: anybody else
    /// could write the header too. Place first, before anything that reads the address.
    /// </summary>
    public static IApplicationBuilder UseVisitorAddress(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            ForwardedForHeaderName = Header,
            ForwardLimit = 1,
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var range in Cloudflare)
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(range));
        }

        return app.UseForwardedHeaders(options);
    }
}