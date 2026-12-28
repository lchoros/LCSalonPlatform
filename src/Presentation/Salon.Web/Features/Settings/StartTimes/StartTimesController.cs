using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Settings.StartTimes;

/// <summary>Which start times clients booking online are offered (ADR 0111), and how far ahead (ADR 0171).</summary>
public sealed record GetStartTimesQuery : IQuery<SaveStartTimesCommand>;

/// <summary>The form as posted. An unticked box is not posted, which is "off".</summary>
/// <param name="TidyStartTimes">Offer start times that suit the diary.</param>
/// <param name="MaxAdvanceDays">How many days ahead clients book online.</param>
public sealed record SaveStartTimesCommand(bool TidyStartTimes, int? MaxAdvanceDays) : ICommand<bool>;

public sealed class SaveStartTimesValidator : AbstractValidator<SaveStartTimesCommand>
{
    public SaveStartTimesValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.MaxAdvanceDays)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage(_ => localizer["Settings.StartTimes.Validation.DaysRequired"])
            .InclusiveBetween(BookingSettings.MinAdvanceDays, BookingSettings.DeskAdvanceDays)
            .WithMessage(_ => localizer.Format("Settings.StartTimes.Validation.DaysRange", BookingSettings.MinAdvanceDays, BookingSettings.DeskAdvanceDays));
    }
}

public sealed class GetStartTimesHandler(ISettingService settings) : IRequestHandler<GetStartTimesQuery, SaveStartTimesCommand>
{
    public async Task<SaveStartTimesCommand> HandleAsync(GetStartTimesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken);
        return new SaveStartTimesCommand(rules.TidyStartTimes, rules.OnlineAdvanceDays());
    }
}

public sealed class SaveStartTimesHandler(ISettingService settings) : IRequestHandler<SaveStartTimesCommand, bool>
{
    public async Task<bool> HandleAsync(SaveStartTimesCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The validator has run in the pipeline; this only narrows the type.
        if (request.MaxAdvanceDays is not { } days)
        {
            return false;
        }

        // Load first: the booking rules this form does not show must keep their values.
        var current = await settings.LoadAsync<BookingSettings>(cancellationToken);
        current.TidyStartTimes = request.TidyStartTimes;
        current.MaxAdvanceDays = days;
        await settings.SaveAsync(current, cancellationToken);
        return true;
    }
}

/// <summary>
/// <c>/admin/settings/start-times</c> (ADR 0111): the owner ticks whether clients booking online are offered start
/// times that suit the diary, off to begin with, and says how many days ahead they book (ADR 0171). The desk is
/// restricted by neither. Behind <c>Settings.Manage</c>.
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

        // A value that did not even bind (letters in a number) is reported by MVC; the rules themselves run in the pipeline.
        if (!ModelState.IsValid)
        {
            return View(new StartTimesViewModel(form, null));
        }

        try
        {
            await dispatcher.SendAsync(form, cancellationToken);
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(new StartTimesViewModel(form, null));
        }

        SetFlash(localizer["Settings.StartTimes.Saved"]);
        return RedirectToAction(nameof(Index));
    }
}

public sealed record StartTimesViewModel(SaveStartTimesCommand Form, string? Flash);