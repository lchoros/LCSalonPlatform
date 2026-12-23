using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Infrastructure;
using Salon.Web.Models;

namespace Salon.Web.Controllers;

public sealed class HomeController(ITenantContext tenantContext, IOptionsMonitor<FeaturesOptions> features) : SalonControllerBase
{
    /// <summary>
    /// A salon's own address opens on its service list (ADR 0139), where each service has its price and a Book button,
    /// as clients know from Versum; not a permanent redirect, so the choice can be taken back. The platform's own address
    /// shows Bookleo's page.
    /// </summary>
    public IActionResult Index()
        => tenantContext.TenantId is not null
            ? Redirect(PublicBookingDefaults.BookPath)
            : View(new HomeViewModel(features.CurrentValue.SignUp));

    /// <summary>
    /// The page behind an unhandled error. The pipeline re-executes here with the method of the request that failed,
    /// a POST included, so the page asks for no anti-forgery token: it changes nothing and only says what happened.
    /// </summary>
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
        => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });

    /// <summary>
    /// The page behind an empty error status (ADR 0087): the pipeline re-executes here for a 404, 403, 429 and the
    /// like, the status stays what it was, and a person reads a sentence instead of a blank screen. A caller that
    /// did not ask for HTML (fetch, htmx, a script) keeps the bare status it can act on. Like the error page it is
    /// reached with the failed request's own method, so it asks for no anti-forgery token (ADR 0106): a refused POST
    /// keeps its 404 or 403 instead of becoming a 400.
    /// </summary>
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Status(int id)
    {
        if (!Request.Headers.Accept.Any(value => value?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true))
        {
            return StatusCode(id);
        }

        Response.StatusCode = id;
        return View(new StatusViewModel(StatusViewModel.KindOf(id), User.Identity?.IsAuthenticated == true));
    }
}