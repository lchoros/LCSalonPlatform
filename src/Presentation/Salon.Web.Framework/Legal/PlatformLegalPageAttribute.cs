using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Web.Framework.Tenancy;

namespace Salon.Web.Framework.Legal;

/// <summary>
/// The action answers on the platform's own address only, and only while <see cref="OperatorOptions"/> is complete
/// (ADR 0174). A constraint on the choice of action, not a filter: <c>/privacy</c> is also the address of a salon's own
/// notice (ADR 0063), and there this action must step aside. The host decides, because the salon in scope is not known
/// yet when the route is chosen.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PlatformLegalPageAttribute : Attribute, IActionConstraint
{
    public int Order => 0;

    public bool Accept(ActionConstraintContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.RouteContext.HttpContext;
        var tenancy = http.RequestServices.GetRequiredService<IOptions<TenancyOptions>>().Value;
        return http.RequestServices.GetRequiredService<IOptionsMonitor<OperatorOptions>>().CurrentValue.IsComplete
            && !SubdomainTenantSlugParser.TryGetSlug(http.Request.Host, tenancy.BaseDomains, tenancy.Hosts, out _);
    }
}