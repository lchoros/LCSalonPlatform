using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Catalog.FileServices;

/// <summary>
/// Filing a category's services under its subcategories at <c>/admin/services/categories/{id}/file</c> (ADR 0110), for
/// signed-in users with <see cref="Permissions.CatalogManage"/> like the categories page it is reached from. GET lists
/// the family with a picker per service, pre-set where the name suggests a subcategory; one POST saves the whole page
/// and lands back on the categories page with how many services moved. An id that is not a top-level category of this
/// salon with subcategories is a 404 on both verbs; an answer outside the family re-renders the page with the message
/// under <see cref="ErrorKey"/> and nothing moved.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.CatalogManage)]
[Route("admin/services/categories")]
public sealed class FileServicesController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    public const string ErrorKey = "Answers";

    private const string CategoriesPath = "/admin/services/categories";

    [HttpGet("{id:guid}/file")]
    public Task<IActionResult> Index(Guid id, CancellationToken cancellationToken) => RenderAsync(id, cancellationToken);

    [HttpPost("{id:guid}/file")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(Guid id, List<FilingAnswer>? answers, CancellationToken cancellationToken)
    {
        // A value that did not even bind (not an id) is as unknown as another salon's id: refuse the save, keep the page.
        if (!ModelState.IsValid)
        {
            ModelState.Clear();
            ModelState.AddModelError(ErrorKey, localizer["Catalog.FileServices.Validation.UnknownService"]);
            return await RenderAsync(id, cancellationToken);
        }

        int moved;
        try
        {
            moved = await dispatcher.SendAsync(new FileServicesCommand(id, answers ?? []), cancellationToken);
        }
        catch (ValidationException ex) when (ex.Errors.Any(e => e.PropertyName == nameof(FileServicesCommand.CategoryId)))
        {
            return NotFound();
        }
        catch (ValidationException ex)
        {
            foreach (var message in ex.Errors.Select(e => e.ErrorMessage).Distinct(StringComparer.Ordinal))
            {
                ModelState.AddModelError(ErrorKey, message);
            }

            return await RenderAsync(id, cancellationToken);
        }

        SetFlash(moved == 0 ? localizer["Catalog.FileServices.NothingChanged"] : localizer.Plural("Catalog.FileServices.Filed", moved));
        return Redirect(CategoriesPath);
    }

    /// <summary>The page as the database has it now: after a refused save the pickers show the current places again.</summary>
    private async Task<IActionResult> RenderAsync(Guid id, CancellationToken cancellationToken)
    {
        var page = await dispatcher.SendAsync(new FileServicesQuery(id), cancellationToken);
        return page is null ? NotFound() : View("Index", page);
    }
}