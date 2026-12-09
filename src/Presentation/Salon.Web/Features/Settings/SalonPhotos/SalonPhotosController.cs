using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Settings.SalonPhotos;

/// <summary>
/// The photos of the salon (ADR 0117), behind <see cref="Permissions.SettingsManage"/> like the "About us" tab they sit
/// on: <c>POST /admin/settings/about-us/photos</c> adds one, <c>…/photos/{id}/move</c> moves one a place up or down and
/// <c>…/photos/{id}/remove</c> deletes one. The form itself is on that tab (the <c>SalonPhotosForm</c> view component),
/// so every answer goes back there, to the photos, with a confirmation or with the reason a file was refused.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route(SalonPhotoForm.Route)]
public sealed class SalonPhotosController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>
    /// Far above the cap on purpose: a photo straight from a phone camera is several megabytes, and its owner should
    /// read why it was refused instead of meeting a bare "request too large" page.
    /// </summary>
    private const long RequestLimitBytes = 16 * 1024 * 1024;

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimitBytes)]
    public async Task<IActionResult> Add(IFormFile? photo, string? description, CancellationToken cancellationToken)
    {
        if (photo is not null && photo.Length > PictureRules.MaxBytes)
        {
            // Too large is known from the length alone; the file is not read into memory to be told so again.
            return Answer(problem: Refusal(SalonPhotoOutcome.TooLarge));
        }

        var content = Array.Empty<byte>();
        if (photo is { Length: > 0 })
        {
            using var buffer = new MemoryStream((int)photo.Length);
            await photo.CopyToAsync(buffer, cancellationToken);
            content = buffer.ToArray();
        }

        var outcome = await dispatcher.SendAsync(new AddSalonPhotoCommand(content, description), cancellationToken);
        return outcome == SalonPhotoOutcome.Saved
            ? Answer(flash: localizer["Settings.SalonPhotos.Added"])
            : Answer(problem: Refusal(outcome));
    }

    [HttpPost("{id:guid}/move")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Move(Guid id, string? direction, CancellationToken cancellationToken)
    {
        // Only the two names: a number would parse too, and a number is not something the form sends.
        if (!Enum.GetNames<SalonPhotoMove>().Contains(direction, StringComparer.Ordinal))
        {
            return BadRequest();
        }

        if (!await dispatcher.SendAsync(new MoveSalonPhotoCommand(id, Enum.Parse<SalonPhotoMove>(direction!)), cancellationToken))
        {
            return NotFound();
        }

        return Answer(flash: localizer["Settings.SalonPhotos.Moved"]);
    }

    [HttpPost("{id:guid}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken)
    {
        if (!await dispatcher.SendAsync(new RemoveSalonPhotoCommand(id), cancellationToken))
        {
            return NotFound();
        }

        return Answer(flash: localizer["Settings.SalonPhotos.Removed"]);
    }

    /// <summary>Back to the photos on the "About us" tab, with the answer left where the form reads it.</summary>
    private RedirectResult Answer(string? flash = null, string? problem = null)
    {
        TempData[flash is null ? SalonPhotoForm.ProblemKey : SalonPhotoForm.FlashKey] = flash ?? problem;
        return Redirect(SalonPhotoForm.ReturnPath);
    }

    private string Refusal(SalonPhotoOutcome outcome) => outcome switch
    {
        SalonPhotoOutcome.TooLarge => localizer.Format("Settings.SalonPhotos.Problem.TooLarge", PictureRules.MaxKilobytes),
        SalonPhotoOutcome.NotAPicture => localizer["Settings.SalonPhotos.Problem.NotAPicture"],
        SalonPhotoOutcome.NoDescription => localizer["Settings.SalonPhotos.Problem.NoDescription"],
        SalonPhotoOutcome.DescriptionTooLong => localizer.Format("Settings.SalonPhotos.Problem.DescriptionTooLong", SalonPhotoRules.DescriptionMaxLength),
        SalonPhotoOutcome.Full => localizer.Format("Settings.SalonPhotos.Problem.Full", SalonPhotoRules.MaxPhotos),
        _ => localizer["Settings.SalonPhotos.Problem.Empty"],
    };
}
