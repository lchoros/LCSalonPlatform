using Microsoft.AspNetCore.Mvc;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Services.Settings;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Components;

/// <summary>
/// The salon's own logo in the back office (ADR 0132, follow-up): at the top of the side menu and of the phone's top
/// bar in place of the platform's name, with the salon's name as its alt text, and at the top of a receipt. Without a
/// logo the menu and the bar carry exactly what they did before and the receipt nothing more. The logo's id, version
/// and size are read once per request however many places ask (<see cref="ISalonLogoService.CurrentAsync"/>), and the
/// salon's name comes from the cached tenant lookup; the layout and the receipt hold no query of their own (ADR 0043).
/// </summary>
public sealed class BackOfficeLogoViewComponent(ISalonLogoService logos, ITenantContext tenantContext, ITenantLookup tenants) : ViewComponent
{
    public const string Sidebar = "Sidebar";

    public const string TopBar = "TopBar";

    public const string Receipt = "Receipt";

    /// <param name="place"><see cref="Sidebar"/>, <see cref="TopBar"/> or <see cref="Receipt"/>.</param>
    public async Task<IViewComponentResult> InvokeAsync(string place)
    {
        var view = place switch
        {
            Sidebar or TopBar or Receipt => place,
            _ => throw new ArgumentOutOfRangeException(nameof(place), place, "A place in the back office that shows the salon's logo."),
        };

        var none = new BackOfficeLogo(null, string.Empty);
        if (tenantContext.TenantId is not { } salonId || await logos.CurrentAsync(HttpContext.RequestAborted) is not { } logo)
        {
            return View(view, none);
        }

        if ((await tenants.FindByIdAsync(salonId, HttpContext.RequestAborted))?.Name is not { } name)
        {
            return View(view, none);
        }

        // The menus are smaller than the public header; the receipt is a page of its own and takes the header's box.
        var box = view == Receipt ? SalonLogoRules.Box(logo.Size) : SalonLogoRules.MenuBox(logo.Size);
        return View(view, new BackOfficeLogo(new SalonLogoPicture(SalonLogoAddress.For(logo.Id, logo.Version), box.Width, box.Height), name));
    }
}

/// <param name="Logo">The logo and its box; null where the salon has none.</param>
/// <param name="Name">The salon's name: the logo's alt text in the menus.</param>
public sealed record BackOfficeLogo(SalonLogoPicture? Logo, string Name);