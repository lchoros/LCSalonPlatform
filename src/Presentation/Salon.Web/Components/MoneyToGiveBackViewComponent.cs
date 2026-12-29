using Microsoft.AspNetCore.Mvc;
using Salon.Core.Identity;
using Salon.Services.Payments;

namespace Salon.Web.Components;

/// <summary>
/// "2 cancelled visits are waiting for money back" with a link to the list (ADR 0173), on the dashboard. Renders nothing
/// when nobody is waiting, or when the reader may not open the list.
/// </summary>
public sealed class MoneyToGiveBackViewComponent(IMoneyBackService moneyBack) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!UserClaimsPrincipal.HasClaim(UserClaimTypes.Permission, Permissions.PaymentsRecord)
            || !UserClaimsPrincipal.HasClaim(UserClaimTypes.Permission, Permissions.ClientsView))
        {
            return Content(string.Empty);
        }

        var count = (await moneyBack.ListToDoAsync(HttpContext.RequestAborted)).Count;
        return count == 0 ? Content(string.Empty) : View(count);
    }
}