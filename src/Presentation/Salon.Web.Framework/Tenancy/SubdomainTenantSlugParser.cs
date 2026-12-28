using Microsoft.AspNetCore.Http;

namespace Salon.Web.Framework.Tenancy;

/// <summary>Extracts the tenant slug from "{slug}.{base-domain}". Pure function, unit tested.</summary>
public static class SubdomainTenantSlugParser
{
    /// <summary>The platform's own name under the base domain, where its pages that belong to no salon are.</summary>
    public const string PlatformLabel = "app";

    /// <summary>
    /// As <see cref="TryGetSlug(HostString, IEnumerable{string}, out string)"/>, with an exact host named in
    /// <paramref name="hosts"/> (host name to slug, any case) standing for its salon first (ADR 0137).
    /// </summary>
    public static bool TryGetSlug(HostString host, IEnumerable<string> baseDomains, IDictionary<string, string>? hosts, out string slug)
    {
        if (hosts is { Count: > 0 } && !string.IsNullOrEmpty(host.Host))
        {
            foreach (var (name, mappedSlug) in hosts)
            {
                if (string.Equals(name, host.Host, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(mappedSlug))
                {
                    slug = mappedSlug.Trim().ToLowerInvariant();
                    return true;
                }
            }
        }

        return TryGetSlug(host, baseDomains, out slug);
    }

    public static bool TryGetSlug(HostString host, IEnumerable<string> baseDomains, out string slug)
    {
        ArgumentNullException.ThrowIfNull(baseDomains);
        slug = string.Empty;

        var hostName = host.Host;
        if (string.IsNullOrEmpty(hostName))
        {
            return false;
        }

        foreach (var baseDomain in baseDomains)
        {
            if (string.Equals(hostName, baseDomain, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var suffix = "." + baseDomain;
            if (!hostName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var candidate = hostName[..^suffix.Length];
            if (candidate.Length == 0
                || candidate.Contains('.', StringComparison.Ordinal)
                || IsPlatformLabel(candidate))
            {
                return false;
            }

            slug = candidate.ToLowerInvariant();
            return true;
        }

        return false;
    }

    /// <summary>
    /// www and app stand for the platform, never a salon: app.bookleo.co.uk holds the app's own pages (sign in to your
    /// salon, sign-up, the jobs dashboard) while the base domain itself is the product's website. Both names are
    /// reserved, so no salon can have them (<see cref="Core.Tenancy.TenantSlugRules"/>).
    /// </summary>
    private static bool IsPlatformLabel(string label)
        => string.Equals(label, "www", StringComparison.OrdinalIgnoreCase)
            || string.Equals(label, PlatformLabel, StringComparison.OrdinalIgnoreCase);
}