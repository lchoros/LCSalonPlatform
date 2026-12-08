using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Settings.ButtonColour;

/// <summary>The colour the salon's buttons wear now (ADR 0105).</summary>
public sealed record GetButtonColourQuery : IQuery<SaveButtonColourCommand>;

/// <param name="Colour">One of <see cref="ButtonColours.All"/>.</param>
public sealed record SaveButtonColourCommand(string? Colour) : ICommand<bool>;

public sealed class SaveButtonColourValidator : AbstractValidator<SaveButtonColourCommand>
{
    public SaveButtonColourValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Colour)
            .Must(ButtonColours.IsOffered)
            .WithMessage(_ => localizer["Settings.Look.Validation.Colour"]);
    }
}

public sealed class GetButtonColourHandler(ISettingService settings) : IRequestHandler<GetButtonColourQuery, SaveButtonColourCommand>
{
    public async Task<SaveButtonColourCommand> HandleAsync(GetButtonColourQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var look = await settings.LoadAsync<LookSettings>(cancellationToken);
        return new SaveButtonColourCommand(ButtonColours.Normalize(look.ButtonColour));
    }
}

public sealed class SaveButtonColourHandler(ISettingService settings) : IRequestHandler<SaveButtonColourCommand, bool>
{
    public async Task<bool> HandleAsync(SaveButtonColourCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var look = await settings.LoadAsync<LookSettings>(cancellationToken);
        look.ButtonColour = ButtonColours.Normalize(request.Colour);
        await settings.SaveAsync(look, cancellationToken);
        return true;
    }
}

/// <summary>
/// <c>/admin/settings/look</c> (ADR 0105): the owner picks the colour of the salon's buttons and chosen states from a
/// few calm colours, each shown as a sample button. The salon's booking pages and its back office wear it. Behind
/// <c>Settings.Manage</c>.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/look")]
public sealed class ButtonColourController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(new ButtonColourViewModel(await dispatcher.SendAsync(new GetButtonColourQuery(), cancellationToken), TakeFlash(), null));

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(SaveButtonColourCommand form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        try
        {
            await dispatcher.SendAsync(form, cancellationToken);
            SetFlash(localizer["Settings.Look.Saved"]);
            return RedirectToAction(nameof(Index));
        }
        catch (ValidationException ex)
        {
            var current = await dispatcher.SendAsync(new GetButtonColourQuery(), cancellationToken);
            return View(new ButtonColourViewModel(current, null, string.Join(" ", ex.Errors.Select(e => e.ErrorMessage))));
        }
    }
}

/// <param name="Error">A refused save, already localized.</param>
public sealed record ButtonColourViewModel(SaveButtonColourCommand Form, string? Flash, string? Error)
{
    /// <summary>The colours on offer, each with the resource key of its name and whether it is the one chosen.</summary>
    public IEnumerable<(string Colour, string NameKey, bool Chosen)> Choices
        => ButtonColours.All.Select(c => (c, $"Settings.Look.Colour.{char.ToUpperInvariant(c[0])}{c[1..]}", c == Form.Colour));
}