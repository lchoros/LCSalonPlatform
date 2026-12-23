using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Tenancy;

namespace Salon.Web.Features.Identity.FindSalon;

/// <param name="Salon">What the person typed, shown back in the box.</param>
/// <param name="AddressSuffix">The rest of a salon's address after its name, e.g. ".bookleo.co.uk".</param>
/// <param name="NotFound">True when what was typed leads to no open salon.</param>
public sealed record FindSalonViewModel(string Salon, string AddressSuffix, bool NotFound);

/// <summary>
/// "Sign in to your salon" at <c>/signin</c> on the platform's own address (ADR 0138). Sign-in lives on each salon's own
/// address, where its cookie belongs (ADR 0009), so this page only finds the salon and sends the person there. The
/// salon's address is public by design (its booking pages carry it), so saying a name is unknown gives nothing away.
/// A plain GET form: nothing changes, so no anti-forgery token; the lookup shares the sign-in rate limit.
/// </summary>
[Route("signin")]
public sealed class FindSalonController(
    ITenantContext tenantContext,
    ITenantLookup tenants,
    IPublicUrlBuilder urls,
    IOptions<TenancyOptions> tenancy) : SalonControllerBase
{
    /// <summary>Where staff start once signed in; the salon's sign-in sends them on there.</summary>
    private const string SalonSignInPath = "/admin";

    [HttpGet("")]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public async Task<IActionResult> Find(string? salon, CancellationToken cancellationToken)
    {
        // On a salon's own address the salon is already known.
        if (tenantContext.TenantId is not null)
        {
            return LocalRedirect(SalonSignInPath);
        }

        if (string.IsNullOrWhiteSpace(salon))
        {
            return View(new FindSalonViewModel(string.Empty, Suffix(), NotFound: false));
        }

        var slug = TenantSlugRules.FromTypedAddress(salon);
        var tenant = TenantSlugRules.IsWellFormed(slug) ? await tenants.FindBySlugAsync(slug, cancellationToken) : null;
        return tenant is { IsActive: true }
            ? Redirect(urls.SalonUrl(tenant.Slug, SalonSignInPath))
            : View(new FindSalonViewModel(salon.Trim(), Suffix(), NotFound: true));
    }

    private string Suffix() => "." + (tenancy.Value.BaseDomains.FirstOrDefault() ?? TenancyOptions.DefaultBaseDomain);
}