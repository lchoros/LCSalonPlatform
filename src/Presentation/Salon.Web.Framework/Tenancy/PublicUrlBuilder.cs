using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Salon.Services.Notifications;
using Salon.Web.Framework.Booking;

namespace Salon.Web.Framework.Tenancy;

/// <summary>
/// <see cref="IPublicUrlBuilder"/> over the host's tenancy options (ADR 0014): <c>{scheme}://{slug}.{first base domain}[:port]{path}</c>.
/// The scheme is <see cref="TenancyOptions.PublicScheme"/> when set, else https — or http in Development, where there is
/// no certificate for <c>*.localhost</c>. Links are built from configuration, never from the incoming request's Host
/// header, so a spoofed header cannot steer a client to another site.
/// </summary>
internal sealed class PublicUrlBuilder(IOptions<TenancyOptions> options, IHostEnvironment environment) : IPublicUrlBuilder
{
    public string BookingUrl(string tenantSlug) => Build(tenantSlug, PublicBookingDefaults.BookPath);

    public string CancelBookingUrl(string tenantSlug, string publicToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicToken);
        return Build(tenantSlug, PublicBookingDefaults.ShortLinkPath(publicToken));
    }

    public string SalonUrl(string tenantSlug, string pathAndQuery)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pathAndQuery);
        var parts = pathAndQuery.Split('?', 2);
        var address = Build(tenantSlug, parts[0]);
        return parts.Length == 2 ? address + "?" + parts[1] : address;
    }

    public string PlatformUrl(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return BuildOn($"{SubdomainTenantSlugParser.PlatformLabel}.{BaseDomain}", path);
    }

    private string BaseDomain => options.Value.BaseDomains.FirstOrDefault() ?? TenancyOptions.DefaultBaseDomain;

    private string Build(string tenantSlug, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSlug);
        // A salon served on a host of its own (ADR 0137) is linked there; every other salon on its subdomain.
        var slug = tenantSlug.ToLowerInvariant();
        var ownHost = options.Value.Hosts.FirstOrDefault(h => string.Equals(h.Value?.Trim(), slug, StringComparison.OrdinalIgnoreCase)).Key;
        return BuildOn(ownHost ?? $"{slug}.{BaseDomain}", path);
    }

    private string BuildOn(string host, string path)
    {
        var settings = options.Value;
        var scheme = settings.PublicScheme ?? (environment.IsDevelopment() ? Uri.UriSchemeHttp : Uri.UriSchemeHttps);
        var builder = new UriBuilder(scheme, host) { Path = path };
        if (settings.PublicPort is { } port)
        {
            builder.Port = port;
        }

        // AbsoluteUri keeps the path escaped; ToString() would unescape it.
        return builder.Uri.AbsoluteUri;
    }
}