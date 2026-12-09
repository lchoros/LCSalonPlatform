using Microsoft.AspNetCore.Mvc;
using Salon.Core.Identity;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Components;

/// <summary>
/// "My day" in the side menu and on the phone's bottom bar (ADR 0125), only for a login that belongs to a person: a
/// login that belongs to nobody would only find a page saying so. The answer comes from
/// <see cref="ICurrentStaffMember"/>, worked out once per request however many places ask, so the layout holds no
/// query and no rule of its own (ADR 0043).
/// </summary>
public sealed class MyDayLinkViewComponent(ICurrentStaffMember currentStaffMember) : ViewComponent
{
    /// <summary>The address of the MyDay slice; a shared view may only link to it.</summary>
    public const string Path = "/admin/my-day";

    /// <param name="place"><c>Sidebar</c> or <c>Bottom</c>: the two menus draw a link differently.</param>
    public async Task<IViewComponentResult> InvokeAsync(string place)
    {
        if (!UserClaimsPrincipal.HasClaim(UserClaimTypes.Permission, Permissions.BookingsManage)
            || await currentStaffMember.GetAsync(HttpContext.RequestAborted) is null)
        {
            return Content(string.Empty);
        }

        return View(place == "Bottom" ? "Bottom" : "Sidebar", new MyDayLink(Path, HttpContext.Request.Current(Path)));
    }
}

/// <param name="Current"><c>aria-current</c>: "true" on My day itself, null elsewhere.</param>
public sealed record MyDayLink(string Path, string? Current);