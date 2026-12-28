using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Localization;
using Salon.Services.Payments;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Lists;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Payments.MoneyToGiveBack;

/// <summary>
/// <c>/admin/payments/money-back?page=</c> (ADR 0173): the cancelled visits whose money the salon has to give back or was
/// asked for, each with one step to the page that records it, and <c>POST …/{appointmentId}/keep</c> for a late one the
/// salon answers with "keep". No money moves here. Tenant only, behind <see cref="Permissions.PaymentsRecord"/> and
/// <see cref="Permissions.ClientsView"/>, as for returning a deposit. Another salon's id is a 404 like a missing one.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.PaymentsRecord)]
[RequirePermission(Permissions.ClientsView)]
[Route("admin/payments/money-back")]
public sealed class MoneyToGiveBackController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    public const string Path = "/admin/payments/money-back";

    /// <summary>The dashboard, whose line leads here; its slice owns the route.</summary>
    public const string DashboardPath = "/admin";

    private const string ErrorTempDataKey = "MoneyBackError";

    [HttpGet("")]
    public async Task<IActionResult> Index(int? page, CancellationToken cancellationToken)
    {
        var visits = await dispatcher.SendAsync(new MoneyToGiveBackQuery(page), cancellationToken);
        return View(new MoneyToGiveBackViewModel(visits, PagerModel.For(visits, PageAddress), TakeFlash(), TempData[ErrorTempDataKey] as string, CultureInfo.CurrentCulture));
    }

    [HttpPost("{appointmentId:guid}/keep")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Keep(Guid appointmentId, string? note, CancellationToken cancellationToken)
    {
        try
        {
            var byUserId = Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var id) ? id : (Guid?)null;
            switch (await dispatcher.SendAsync(new KeepMoneyCommand(appointmentId, note, byUserId), cancellationToken))
            {
                case KeepMoneyOutcome.NotFound:
                    return NotFound();
                case KeepMoneyOutcome.Kept:
                    SetFlash(localizer["Payments.MoneyBack.Kept"]);
                    break;
                default:
                    TempData[ErrorTempDataKey] = localizer["Payments.MoneyBack.NotOpen"];
                    break;
            }
        }
        catch (ValidationException ex)
        {
            TempData[ErrorTempDataKey] = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage));
        }

        return Redirect(Path);
    }

    public static string PageAddress(int page) => ListUrl.Build(Path, (ListUrl.PageParameter, Math.Max(1, page).ToString(CultureInfo.InvariantCulture)));

    public static string KeepPath(Guid appointmentId) => $"{Path}/{appointmentId}/keep";

    /// <summary>Where the money goes back; the deposit and the checkout slices own the routes.</summary>
    public static string GiveBackPath(Guid appointmentId, bool holdsDeposit) => $"/admin/payments/{(holdsDeposit ? "deposits" : "checkout")}/{appointmentId}";

    /// <summary>A visit's card; the calendar slice owns the route.</summary>
    public static string CardPath(Guid appointmentId) => $"/admin/appointments/calendar/{appointmentId}";
}