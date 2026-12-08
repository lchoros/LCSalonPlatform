using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Salon.Web.Framework.Booking;

namespace Salon.Web.Components;

/// <summary>
/// The menu of a salon's public pages (ADR 0108): the services, which are the booking's first step (ADR 0094),
/// "About us" and the team (ADR 0109). The layout asks for it on a salon's address outside a booking's focused steps and outside the back
/// office; the staff sign-in pages under <c>/account</c> are the back office's door and do not show it either. A view
/// component, not a slice: it links several slices and none may reference another.
/// </summary>
public sealed class PublicMenuViewComponent : ViewComponent
{
    /// <summary>The pages of the menu, in its order.</summary>
    public static IReadOnlyList<PublicMenuItem> Items { get; } =
    [
        new("services", PublicBookingDefaults.BookPath, "Layout.PublicMenu.Services"),
        new("about", "/about", "Layout.PublicMenu.About"),
        new("team", "/team", "Layout.PublicMenu.Team"),
    ];

    /// <summary>False for the back office and the staff sign-in pages.</summary>
    public static bool ShowsOn(PathString path) => !path.StartsWithSegments("/admin") && !path.StartsWithSegments("/account");

    public IViewComponentResult Invoke()
    {
        var path = HttpContext.Request.Path;
        return ShowsOn(path)
            ? View(Items.Select(item => item with { Current = path.StartsWithSegments(item.Path) ? "page" : null }).ToList())
            : Content(string.Empty);
    }
}

/// <param name="Key">Names the link for tests and styles: <c>public-menu-{Key}</c>.</param>
public sealed record PublicMenuItem(string Key, string Path, string LabelKey)
{
    /// <summary>"page" on the link of the page being shown (<c>aria-current</c>), nothing on the others.</summary>
    public string? Current { get; init; }
}