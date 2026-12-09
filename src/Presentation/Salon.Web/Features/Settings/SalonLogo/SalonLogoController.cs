using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Settings.SalonLogo;

/// <summary>
/// The salon's own logo (ADR 0132), behind <see cref="Permissions.SettingsManage"/> like the Look tab it sits on:
/// <c>POST /admin/settings/look/logo</c> puts one in place (replacing the one there was) and <c>…/logo/remove</c>
/// deletes it (asked first on the tab). The form itself is on that tab (the <c>SalonLogoForm</c> view component), so
/// every answer goes back there, to the logo, with a confirmation or with the reason a file was refused.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route(SalonLogoForm.Route)]
public sealed class SalonLogoController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>
    /// Far above the cap on purpose: a picture straight from a camera is several megabytes, and its owner should read
    /// why it was refused instead of meeting a bare "request too large" page.
    /// </summary>
    private const long RequestLimitBytes = 16 * 1024 * 1024;

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimitBytes)]
    public async Task<IActionResult> Set(IFormFile? logo, CancellationToken cancellationToken)
    {
        if (logo is not null && logo.Length > PictureRules.MaxBytes)
        {
            // Too large is known from the length alone; the file is not read into memory to be told so again.
            return Answer(problem: Refusal(SalonLogoOutcome.TooLarge));
        }

        var content = Array.Empty<byte>();
        if (logo is { Length: > 0 })
        {
            using var buffer = new MemoryStream((int)logo.Length);
            await logo.CopyToAsync(buffer, cancellationToken);
            content = buffer.ToArray();
        }

        var outcome = await dispatcher.SendAsync(new SetSalonLogoCommand(content), cancellationToken);
        return outcome == SalonLogoOutcome.Saved
            ? Answer(flash: localizer["Settings.SalonLogo.Saved"])
            : Answer(problem: Refusal(outcome));
    }

    [HttpPost("remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(CancellationToken cancellationToken)
    {
        // A second press (another tab) finds nothing to remove, and says nothing that is not so.
        return await dispatcher.SendAsync(new RemoveSalonLogoCommand(), cancellationToken)
            ? Answer(flash: localizer["Settings.SalonLogo.Removed"])
            : Redirect(SalonLogoForm.ReturnPath);
    }

    /// <summary>Back to the logo on the Look tab, with the answer left where the form reads it.</summary>
    private RedirectResult Answer(string? flash = null, string? problem = null)
    {
        TempData[flash is null ? SalonLogoForm.ProblemKey : SalonLogoForm.FlashKey] = flash ?? problem;
        return Redirect(SalonLogoForm.ReturnPath);
    }

    private string Refusal(SalonLogoOutcome outcome) => outcome switch
    {
        SalonLogoOutcome.TooLarge => localizer.Format("Settings.SalonLogo.Problem.TooLarge", PictureRules.MaxKilobytes),
        SalonLogoOutcome.NotAPicture => localizer["Settings.SalonLogo.Problem.NotAPicture"],
        _ => localizer["Settings.SalonLogo.Problem.Empty"],
    };
}