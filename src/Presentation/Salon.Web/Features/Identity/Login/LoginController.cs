using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Services.Identity;
using Salon.Services.Localization;
using Salon.Services.Staff;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.Login;

/// <summary>
/// Sign-in form at <c>/account/login</c> on a salon's own host (ADR 0009); the platform domain has no login. A valid post
/// issues the cookie and follows a <em>local</em> return URL, otherwise lands on the dashboard (ADR 0084) — or, for a
/// Staff login that belongs to a person, on that person's own day (ADR 0125). A failed post re-renders with one generic
/// message; only a lockout reads differently. The POST is rate-limited per address.
/// </summary>
[RequireTenant]
[Route("account")]
public sealed class LoginController(
    IDispatcher dispatcher,
    ITenantContext tenantContext,
    IStaffLoginService people,
    ICurrentStaffMember currentStaffMember,
    ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>
    /// Today at a glance, which every role may open; the Dashboard slice owns the route. Only staff sign in here, so
    /// the public price list a client reads is not where their day starts.
    /// </summary>
    private const string DefaultLanding = "/admin";

    /// <summary>The day of the person a Staff login belongs to (ADR 0125); the MyDay slice owns the route.</summary>
    private const string MyDayLanding = "/admin/my-day";

    [HttpGet("login")]
    public async Task<IActionResult> Login(string? returnUrl, CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var ownDay = User.HasClaim(UserClaimTypes.Role, nameof(Role.Staff)) && await currentStaffMember.GetAsync(cancellationToken) is not null;
            return LocalRedirect(SafeReturnUrl(returnUrl, ownDay));
        }

        return View(new LoginForm(string.Empty, string.Empty, returnUrl));
    }

    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public async Task<IActionResult> Login(LoginForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var redacted = form with { Password = string.Empty };
        bool ownDay;

        try
        {
            var result = await dispatcher.SendAsync(new LoginCommand(form.Email, form.Password), cancellationToken);
            if (!result.Succeeded)
            {
                ModelState.AddModelError(
                    string.Empty,
                    result.LockedOut
                        ? localizer.Format("Identity.Login.LockedOut", (int)LockoutPolicy.LockoutDuration.TotalMinutes)
                        : localizer["Identity.Login.Failed"]);
                return View(redacted);
            }

            // [RequireTenant] has already refused tenant-less requests; this only narrows the type.
            var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("Sign-in requires a tenant in scope.");
            await HttpContext.SignInAsync(
                SalonAuthenticationDefaults.Scheme,
                ClaimsFactory.Create(result.User!, tenantId),
                new AuthenticationProperties { IsPersistent = false });

            // This request carries no principal yet, so the link is asked of the login that has just signed in.
            ownDay = result.User!.Role == Role.Staff && await people.FindForLoginAsync(result.User.Id, cancellationToken) is not null;
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(redacted);
        }

        return LocalRedirect(SafeReturnUrl(form.ReturnUrl, ownDay));
    }

    /// <summary>
    /// Only a path on this host is followed; anything absolute, protocol-relative or odd goes to the landing: a Staff
    /// login that belongs to a person starts on its own day, everybody else on the dashboard.
    /// </summary>
    private string SafeReturnUrl(string? returnUrl, bool ownDay)
        => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : ownDay ? MyDayLanding : DefaultLanding;
}