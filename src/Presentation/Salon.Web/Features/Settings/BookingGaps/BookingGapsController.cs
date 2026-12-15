using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Settings.BookingGaps;

/// <summary>Whether clients booking online may be offered a time inside another visit's processing gap (ADR 0135).</summary>
public sealed record GetBookingGapsQuery : IQuery<SaveBookingGapsCommand>;

/// <summary>The tick as posted. An unticked box is not posted, which is "off".</summary>
/// <param name="OnlineBookingInGaps">Offer clients a time inside another visit's processing gap.</param>
public sealed record SaveBookingGapsCommand(bool OnlineBookingInGaps) : ICommand<bool>;

public sealed class GetBookingGapsHandler(ISettingService settings) : IRequestHandler<GetBookingGapsQuery, SaveBookingGapsCommand>
{
    public async Task<SaveBookingGapsCommand> HandleAsync(GetBookingGapsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken);
        return new SaveBookingGapsCommand(rules.OnlineBookingInGaps);
    }
}

public sealed class SaveBookingGapsHandler(ISettingService settings) : IRequestHandler<SaveBookingGapsCommand, bool>
{
    public async Task<bool> HandleAsync(SaveBookingGapsCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Load first: the booking rules this form does not show must keep their values.
        var current = await settings.LoadAsync<BookingSettings>(cancellationToken);
        current.OnlineBookingInGaps = request.OnlineBookingInGaps;
        await settings.SaveAsync(current, cancellationToken);
        return true;
    }
}

/// <summary>
/// <c>/admin/settings/booking-gaps</c> (ADR 0135): the owner ticks whether clients booking online may be offered a time
/// inside another visit's processing gap. Off to begin with; the desk and the diary are never held by it. Behind
/// <c>Settings.Manage</c>.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/booking-gaps")]
public sealed class BookingGapsController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(new BookingGapsViewModel(await dispatcher.SendAsync(new GetBookingGapsQuery(), cancellationToken), TakeFlash()));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SaveBookingGapsCommand form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        await dispatcher.SendAsync(form, cancellationToken);
        SetFlash(localizer["Settings.BookingGaps.Saved"]);
        return RedirectToAction(nameof(Index));
    }
}

public sealed record BookingGapsViewModel(SaveBookingGapsCommand Form, string? Flash);