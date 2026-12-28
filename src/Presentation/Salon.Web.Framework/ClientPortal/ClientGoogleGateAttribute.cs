using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Web.Framework.Infrastructure;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// The door of "Continue with Google" (ADR 0163): a plain 404 before the anti-forgery check while it is switched off or
/// not set up, like <see cref="ClientPasswordGateAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ClientGoogleGateAttribute : Attribute, IAuthorizationFilter
{
    /// <summary>For the one address Google comes back to, which belongs to no salon.</summary>
    public bool OnPlatform { get; set; }

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var services = context.HttpContext.RequestServices;
        var open = OnPlatform
            ? ClientSignIn.GoogleIsOn(
                services.GetRequiredService<IOptionsMonitor<FeaturesOptions>>().CurrentValue,
                services.GetRequiredService<IOptionsMonitor<GoogleOptions>>().CurrentValue)
            : services.GetRequiredService<IClientSignIn>().ByGoogle;
        if (!open)
        {
            context.Result = new NotFoundResult();
        }
    }
}