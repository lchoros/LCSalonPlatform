using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Services.Catalog;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Catalog.SetServicePhoto;

/// <summary>
/// The picture of a service (ADR 0100), for signed-in users with <see cref="Permissions.CatalogManage"/> (the
/// permission the service edit page asks): <c>POST /admin/services/{id}/photo</c> takes the picture and
/// <c>POST …/photo/remove</c> deletes it. The form itself sits on the service edit page (the <c>ServicePhotoForm</c>
/// view component), so both answers go back there, with a confirmation or with the reason the file was refused.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.CatalogManage)]
[Route("admin/services/{id:guid}/photo")]
public sealed class SetServicePhotoController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>
    /// Far above the cap on purpose: a picture straight from a phone camera is several megabytes, and its owner
    /// should read why it was refused instead of meeting a bare "request too large" page.
    /// </summary>
    private const long RequestLimitBytes = 16 * 1024 * 1024;

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimitBytes)]
    public async Task<IActionResult> Upload(Guid id, IFormFile? photo, CancellationToken cancellationToken)
    {
        if (photo is not null && photo.Length > PictureRules.MaxBytes)
        {
            // Too large is known from the length alone; the file is not read into memory to be told so again.
            SetProblem(Refusal(ServicePhotoOutcome.TooLarge));
            return Redirect(EditPath(id));
        }

        var content = Array.Empty<byte>();
        if (photo is { Length: > 0 })
        {
            using var buffer = new MemoryStream((int)photo.Length);
            await photo.CopyToAsync(buffer, cancellationToken);
            content = buffer.ToArray();
        }

        var outcome = await dispatcher.SendAsync(new SetServicePhotoCommand(id, content), cancellationToken);
        if (outcome == ServicePhotoOutcome.NoSuchService)
        {
            return NotFound();
        }

        if (outcome == ServicePhotoOutcome.Saved)
        {
            SetFlash(localizer["Catalog.Photo.Saved"]);
        }
        else
        {
            SetProblem(Refusal(outcome));
        }

        return Redirect(EditPath(id));
    }

    [HttpPost("remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken)
    {
        if (!await dispatcher.SendAsync(new RemoveServicePhotoCommand(id), cancellationToken))
        {
            return NotFound();
        }

        SetFlash(localizer["Catalog.Photo.Removed"]);
        return Redirect(EditPath(id));
    }

    /// <summary>The service edit page, where the picture form is shown; the EditService slice owns the route.</summary>
    public static string EditPath(Guid id) => $"/admin/services/{id}";

    private string Refusal(ServicePhotoOutcome outcome) => outcome switch
    {
        ServicePhotoOutcome.TooLarge => localizer.Format("Catalog.Photo.Problem.TooLarge", PictureRules.MaxKilobytes),
        ServicePhotoOutcome.NotAPicture => localizer["Catalog.Photo.Problem.NotAPicture"],
        _ => localizer["Catalog.Photo.Problem.Empty"],
    };
}