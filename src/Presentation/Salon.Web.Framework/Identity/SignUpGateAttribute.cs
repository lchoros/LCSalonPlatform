using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Framework.Identity;

/// <summary>
/// The door of public sign-up (ADR 0075, ADR 0169): a plain 404 while <see cref="FeaturesOptions.SignUp"/> is off, and
/// always on a salon's own address.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SignUpGateAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var services = context.HttpContext.RequestServices;
        if (!services.GetRequiredService<IOptionsMonitor<FeaturesOptions>>().CurrentValue.SignUp
            || services.GetRequiredService<ITenantContext>().TenantId is not null)
        {
            context.Result = new NotFoundResult();
        }
    }
}