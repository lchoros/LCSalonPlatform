using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.SignUp;

/// <param name="SalonName">The name as the salon typed it.</param>
/// <param name="SignInUrl">The new salon's own admin address, where the owner signs in with what they just chose.</param>
public sealed record SignUpDoneViewModel(string SalonName, string SignInUrl);

/// <summary>
/// Public sign-up on the platform's own address (ADR 0075): a salon and its owner's login in one form, opened by the
/// link that proves the email address (ADR 0169). Opening the link uses nothing, so a mail scanner that follows it does
/// no harm; the POST checks it again. The pages with the link in them are never cached and never send their address to
/// another site. The done page hands the owner their salon's sign-in address; the sign-in itself happens there, on the
/// salon's host, where the cookie belongs.
/// </summary>
[SignUpGate]
[Route("signup")]
public sealed class SignUpController(
    IDispatcher dispatcher,
    ISignUpLinks links,
    ITenantLookup tenants,
    IPublicUrlBuilder urls) : SalonControllerBase
{
    /// <summary>Where the owner lands after signing in: the checklist of what is left to set up (ADR 0068).</summary>
    public const string FirstStopPath = "/admin/settings/getting-started";

    [HttpGet("salon")]
    public IActionResult New(string? token)
    {
        KeepPrivate();
        return links.ReadEmail(token) is { } email ? View(new SignUpForm { Token = token, Email = email }) : View("LinkDead");
    }

    [HttpPost("salon")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.SignUpFormRateLimitPolicy)]
    public async Task<IActionResult> New([FromForm] SignUpForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        KeepPrivate();
        if (links.ReadEmail(form.Token) is not { } email)
        {
            return View("LinkDead");
        }

        form.Email = email;

        // A value that did not even bind is reported by MVC; the rules themselves run in the pipeline.
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        SignUpResult result;
        try
        {
            result = await dispatcher.SendAsync(form.ToCommand(email), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(form);
        }

        // The slug is public by design (it is the salon's address); nothing personal rides in the URL.
        return Redirect($"/signup/done?salon={result.Slug}");
    }

    [HttpGet("done")]
    public async Task<IActionResult> Done(string? salon, CancellationToken cancellationToken)
    {
        var tenant = salon is { Length: > 0 } ? await tenants.FindBySlugAsync(TenantSlugRules.Normalize(salon), cancellationToken) : null;
        return tenant is null || !tenant.IsActive
            ? NotFound()
            : View(new SignUpDoneViewModel(tenant.Name, urls.SalonUrl(tenant.Slug, FirstStopPath)));
    }

    private void KeepPrivate()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}