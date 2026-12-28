using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Salon.Services.Booking;
using Salon.Web.Framework.Booking;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// A page behind a visit's link (route value <c>token</c>) that only the visit's own client may use (ADR 0154), for
/// reading and for changing alike. Anybody else is sent to the page that offers a code, with the way back. A link this
/// salon does not know goes through: the page explains it and has nothing to give away. While clients cannot sign in
/// (<see cref="IClientSignIn.IsOffered"/>) the link alone opens the page, as before.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class VisitOwnerOnlyAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        KeepPrivate(http.Response);
        var signIn = http.RequestServices.GetRequiredService<IClientSignIn>();
        if (signIn.IsOffered && context.RouteData.Values["token"] is string token)
        {
            var session = signIn.Current(http.Request);
            var access = await http.RequestServices.GetRequiredService<IVisitOwnerService>()
                .CheckAsync(token, session?.ClientId, session?.IssuedAt, http.RequestAborted)
                .ConfigureAwait(false);
            if (access is VisitAccess.SignInNeeded or VisitAccess.OtherClient)
            {
                // What a form posted is not carried over: the client comes back to the page and presses the button there.
                var back = HttpMethods.IsGet(http.Request.Method) ? http.Request.Path + http.Request.QueryString : http.Request.Path.ToUriComponent();
                context.Result = new LocalRedirectResult(ClientPortalDefaults.WithReturn(PublicBookingDefaults.OwnerPath(token), back));
                return;
            }

            if (access == VisitAccess.Owner && session is not null)
            {
                signIn.Slide(http.Response, session);
            }
        }

        await next().ConfigureAwait(false);
    }

    /// <summary>The link is in the address: the page is not kept by the browser and the address goes to no other site.</summary>
    public static void KeepPrivate(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
    }
}