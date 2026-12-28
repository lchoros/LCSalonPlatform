using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// The door of signing in with a password (ADR 0159): a plain 404 before the anti-forgery check while
/// <see cref="IClientSignIn.ByPassword"/> is false, like <see cref="ClientPortalGateAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ClientPasswordGateAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.HttpContext.RequestServices.GetRequiredService<IClientSignIn>().ByPassword)
        {
            context.Result = new NotFoundResult();
        }
    }
}
