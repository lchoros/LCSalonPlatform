using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Salon.Services.Identity;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.ResetPassword;

/// <summary>
/// The page a reset link opens (ADR 0145). Opening it uses nothing, so a mail scanner that follows the link cannot spend
/// it; only the form's POST sets the password, and it checks the link again. The page is never cached and never sends
/// its address, with the secret in it, to another site.
/// </summary>
[RequireTenant]
[Route("account")]
public sealed class ResetPasswordController(IPasswordResetService resets, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>The same cap the team pages set; a slice never references another slice, so each names it.</summary>
    public const int MaxPasswordLength = 128;

    [HttpGet("reset-password")]
    public async Task<IActionResult> Index(string? token, CancellationToken cancellationToken)
    {
        KeepPrivate();
        var works = await resets.WorksAsync(token, cancellationToken);
        return View(new ResetPasswordForm { Token = works ? token : null, LinkWorks = works });
    }

    [HttpPost("reset-password")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SalonAuthenticationDefaults.LoginRateLimitPolicy)]
    public async Task<IActionResult> Index(ResetPasswordForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        KeepPrivate();
        if (!await resets.WorksAsync(form.Token, cancellationToken))
        {
            return View(new ResetPasswordForm { LinkWorks = false });
        }

        if (Problem(form) is { } problem)
        {
            ModelState.AddModelError(string.Empty, problem);
            return View(new ResetPasswordForm { Token = form.Token, LinkWorks = true });
        }

        return await resets.ResetAsync(form.Token, form.Password!, cancellationToken)
            ? Redirect("/account/login?reset=done")
            : View(new ResetPasswordForm { LinkWorks = false });
    }

    /// <summary>The rules of every password here (IUserService.MinPasswordLength), and the two typed the same.</summary>
    private string? Problem(ResetPasswordForm form)
    {
        if (form.Password is not { Length: >= IUserService.MinPasswordLength })
        {
            return localizer.Format("Identity.Password.Validation.NewTooShort", IUserService.MinPasswordLength);
        }

        if (form.Password.Length > MaxPasswordLength)
        {
            return localizer.Format("Identity.Password.Validation.NewTooLong", MaxPasswordLength);
        }

        return string.Equals(form.Password, form.ConfirmPassword, StringComparison.Ordinal) ? null : localizer["Identity.Reset.Validation.Mismatch"];
    }

    private void KeepPrivate()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}

public sealed class ResetPasswordForm
{
    public string? Token { get; set; }

    public string? Password { get; set; }

    public string? ConfirmPassword { get; set; }

    /// <summary>Set by the controller, never read from the form.</summary>
    [BindNever]
    public bool LinkWorks { get; set; }
}