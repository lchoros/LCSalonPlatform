using Microsoft.AspNetCore.Mvc;
using Salon.Services.Settings;

namespace Salon.Web.Components;

/// <summary>
/// The salon at the start of its public header (ADR 0132): its own logo when it has one, with its name as the alt text,
/// or its name as text exactly as before. The layout asks for it so it stays thin (ADR 0043); the logo's id, version and
/// size are one small read, never the bytes.
/// </summary>
public sealed class SalonBrandViewComponent(ISalonLogoService logos) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync(string name)
    {
        var logo = await logos.CurrentAsync(HttpContext.RequestAborted);
        return View(new SalonBrandModel(name, logo is null ? null : SalonLogoPicture.Of(logo)));
    }
}

/// <param name="Logo">The logo and its box; null to show the name as text.</param>
public sealed record SalonBrandModel(string Name, SalonLogoPicture? Logo);