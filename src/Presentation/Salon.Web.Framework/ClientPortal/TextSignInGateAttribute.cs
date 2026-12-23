using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// The door of the text-code sign-in of "My bookings" (ADR 0083): closed while <see cref="FeaturesOptions.TextSignIn"/>
/// is off (ADR 0140), because every press of its button texts a code at the salon's cost. A plain 404 before the
/// anti-forgery check, like <see cref="ClientPortalGateAttribute"/>. Clients sign in by the emailed link (ADR 0113).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class TextSignInGateAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.HttpContext.RequestServices.GetRequiredService<IOptionsMonitor<FeaturesOptions>>().CurrentValue.TextSignIn)
        {
            context.Result = new NotFoundResult();
        }
    }
}