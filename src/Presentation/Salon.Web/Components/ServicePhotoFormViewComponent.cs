using Microsoft.AspNetCore.Mvc;
using Salon.Core.Pictures;
using Salon.Services.Catalog;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Components;

/// <summary>
/// The picture of a service on the service edit page (ADR 0100): the picture as clients see it, a form to upload one
/// and, when there is one, a button to remove it. A view component, not a slice: the page belongs to the EditService
/// slice and the two posts to the SetServicePhoto slice, and neither may reference the other. It also shows what the
/// last post left behind, the confirmation or the reason a file was refused.
/// </summary>
public sealed class ServicePhotoFormViewComponent(IServicePhotoService photos) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(Guid serviceId, string? name)
    {
        var version = await photos.VersionAsync(serviceId, HttpContext.RequestAborted);
        return View(new ServicePhotoFormModel(
            name ?? string.Empty,
            ServicePhotoAddress.For(serviceId, version),
            $"/admin/services/{serviceId}/photo",
            string.Join(',', PictureRules.ContentTypes),
            PictureRules.MaxKilobytes,
            TempData[SalonControllerBase.FlashTempDataKey] as string,
            TempData[SalonControllerBase.ProblemTempDataKey] as string));
    }
}

/// <param name="Name">The service's name: the letter shown while there is no picture comes from it.</param>
/// <param name="PhotoPath">The address of the current picture; null when there is none.</param>
/// <param name="UploadPath">Where the picture is posted; removing posts to <see cref="RemovePath"/>. The SetServicePhoto slice owns both.</param>
/// <param name="Accept">The kinds of file the picker offers; the server judges the bytes whatever was picked.</param>
/// <param name="Flash">Confirmation left by the previous request (post-redirect-get), if any.</param>
/// <param name="Problem">Why the last file was refused, if it was.</param>
public sealed record ServicePhotoFormModel(string Name, string? PhotoPath, string UploadPath, string Accept, int MaxKilobytes, string? Flash, string? Problem)
{
    public string RemovePath => UploadPath + "/remove";

    public bool HasPhoto => PhotoPath is not null;
}