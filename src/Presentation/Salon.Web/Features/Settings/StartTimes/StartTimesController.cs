using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Settings.StartTimes;

/// <summary>Which start times clients booking online are offered (ADR 0111).</summary>
public sealed record GetStartTimesQuery : IQuery<SaveStartTimesCommand>;

/// <summary>The tick as posted. An unticked box is not posted, which is "off".</summary>
/// <param name="TidyStartTimes">Offer start times that suit the diary.</param>
public sealed record SaveStartTimesCommand(bool TidyStartTimes) : ICommand<bool>;

public sealed class GetStartTimesHandler(ISettingService settings) : IRequestHandler<GetStartTimesQuery, SaveStartTimesCommand>
{
    public async Task<SaveStartTimesCommand> HandleAsync(GetStartTimesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken);
        return new SaveStartTimesCommand(rules.TidyStartTimes);
    }
}

public sealed class SaveStartTimesHandler(ISettingService settings) : IRequestHandler<SaveStartTimesCommand, bool>
{
    public async Task<bool> HandleAsync(SaveStartTimesCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Load first: the booking rules this form does not show must keep their values.
        var current = await settings.LoadAsync<BookingSettings>(cancellationToken);
        current.TidyStartTimes = request.TidyStartTimes;
        await settings.SaveAsync(current, cancellationToken);
        return true;
    }
}

/// <summary>
/// <c>/admin/settings/start-times</c> (ADR 0111): the owner ticks whether clients booking online are offered start
/// times that suit the diary. Off to begin with; the desk is never restricted by it. Behind <c>Settings.Manage</c>.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/start-times")]
public sealed class StartTimesController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(new StartTimesViewModel(await dispatcher.SendAsync(new GetStartTimesQuery(), cancellationToken), TakeFlash()));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SaveStartTimesCommand form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        await dispatcher.SendAsync(form, cancellationToken);
        SetFlash(localizer["Settings.StartTimes.Saved"]);
        return RedirectToAction(nameof(Index));
    }
}

public sealed record StartTimesViewModel(SaveStartTimesCommand Form, string? Flash);