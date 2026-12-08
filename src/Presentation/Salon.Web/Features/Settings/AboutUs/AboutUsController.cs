using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Settings.AboutUs;

/// <summary>
/// <c>/admin/settings/about-us</c> (ADR 0108): what the salon's "About us" page says about it, behind
/// <c>Settings.Manage</c>. The opening hours and the address on that page come from the rota and the salon details.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/about-us")]
public sealed class AboutUsController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>The page clients read; the ShowAbout slice owns the route.</summary>
    public const string PublicPath = "/about";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var form = await dispatcher.SendAsync(new GetAboutUsQuery(), cancellationToken);
        return View(new AboutUsViewModel(form, TakeFlash()));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SaveAboutUsCommand form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);

        // A tick that is no facility at all never binds, and MVC's own words for it name the property. Say it our way.
        if (!ModelState.IsValid)
        {
            ModelState.Clear();
            ModelState.AddModelError(nameof(SaveAboutUsCommand.Amenities), localizer["Settings.AboutUs.Validation.Amenity"]);
            return View(new AboutUsViewModel(form, null));
        }

        try
        {
            await dispatcher.SendAsync(form, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(new AboutUsViewModel(form, null));
        }

        SetFlash(localizer["Settings.AboutUs.Saved"]);
        return RedirectToAction(nameof(Index));
    }
}

/// <param name="Form">The fields, as saved or as just typed.</param>
public sealed record AboutUsViewModel(SaveAboutUsCommand Form, string? Flash)
{
    /// <summary>Every facility the form offers, in the page's order.</summary>
    public static IReadOnlyList<Amenities> Choices => AboutRules.All;

    public bool IsTicked(Amenities amenity) => Form.Amenities?.Contains(amenity) == true;
}

/// <summary>The words of the form (ADR 0043). A facility has the same name here as on the page clients read.</summary>
public static class AboutUsText
{
    public static string Amenity(ILocalizationService localizer, Amenities amenity)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer[$"Booking.About.Amenity.{amenity}"];
    }
}