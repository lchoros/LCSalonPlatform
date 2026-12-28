using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Core.Cqrs;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.RequestSignUpLink;

/// <param name="Email">What was typed, shown again when it is not an address.</param>
/// <param name="Sent">The answer after a request: the same words for every address.</param>
public sealed record RequestSignUpLinkPage(string? Email, bool Sent);

/// <summary>
/// The first step of starting a salon (ADR 0169), at <c>/signup</c> on the platform's own address: the email address and
/// nothing else. Answers by redirect, so a refresh sends nothing twice.
/// </summary>
[SignUpGate]
[Route("signup")]
public sealed class RequestSignUpLinkController(IDispatcher dispatcher) : SalonControllerBase
{
    [HttpGet("")]
    public IActionResult Index(bool sent = false) => View(new RequestSignUpLinkPage(null, sent));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.SignUpLinkRateLimitPolicy)]
    public async Task<IActionResult> Index([FromForm] string? email, CancellationToken cancellationToken)
    {
        try
        {
            await dispatcher.SendAsync(new RequestSignUpLinkCommand(email ?? string.Empty), cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(new RequestSignUpLinkPage(email, Sent: false));
        }

        return Redirect(SalonAuthenticationDefaults.SignUpPath + "?sent=true");
    }
}