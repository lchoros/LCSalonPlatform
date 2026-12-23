using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Services.Identity;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.ForgotPassword;

/// <summary>
/// "Forgot password?" on a salon's address (ADR 0145): the person types their email and is told the same thing whether
/// or not a login exists, so the page cannot be used to find out who works here. The POST is limited per address like
/// the sign-in form, and answers by redirect so a refresh asks nothing twice.
/// </summary>
[RequireTenant]
[Route("account")]
public sealed class ForgotPasswordController(IPasswordResetService resets) : SalonControllerBase
{
    public const string Path = "/account/forgot-password";

    [HttpGet("forgot-password")]
    public IActionResult Index(bool sent = false)
    {
        Response.Headers.CacheControl = "no-store";
        return View(new ForgotPasswordPage(sent));
    }

    [HttpPost("forgot-password")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public async Task<IActionResult> Index([FromForm] string? email, CancellationToken cancellationToken)
    {
        await resets.RequestAsync(email, cancellationToken);
        return Redirect(Path + "?sent=true");
    }
}

/// <param name="Sent">The answer after a request: the same words for every email.</param>
public sealed record ForgotPasswordPage(bool Sent);