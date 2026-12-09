using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Identity;
using Salon.Services.Localization;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.OwnLook;

/// <summary>The look the signed-in person chose for their own back office (ADR 0128).</summary>
public sealed record GetOwnLookQuery(Guid UserId) : IQuery<Look>;

/// <param name="UserId">Always the signed-in login's own, from its cookie; the form cannot name anybody.</param>
/// <param name="Look">The posted word: <c>light</c>, <c>dark</c> or <c>device</c> (<see cref="Looks"/>).</param>
public sealed record SaveOwnLookCommand(Guid UserId, string? Look) : ICommand<bool>;

public sealed class SaveOwnLookValidator : AbstractValidator<SaveOwnLookCommand>
{
    public SaveOwnLookValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Look)
            .Must(value => Looks.TryParse(value, out _))
            .WithMessage(_ => localizer["Identity.Look.Validation"]);
    }
}

public sealed class GetOwnLookHandler(IOwnLookService looks) : IRequestHandler<GetOwnLookQuery, Look>
{
    public Task<Look> HandleAsync(GetOwnLookQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return looks.GetAsync(request.UserId, cancellationToken);
    }
}

/// <summary>False when the login is not an active one of this salon (it was turned off a moment ago).</summary>
public sealed class SaveOwnLookHandler(IOwnLookService looks) : IRequestHandler<SaveOwnLookCommand, bool>
{
    public Task<bool> HandleAsync(SaveOwnLookCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Looks.TryParse(request.Look, out var look)
            ? looks.SetAsync(request.UserId, look, cancellationToken)
            : throw new InvalidOperationException("The validator lets only a look on offer through.");
    }
}

/// <summary>
/// <c>/admin/look</c> (ADR 0128): any signed-in person of the salon, whatever their role, picks light, dark or the same
/// as their device for their own back office. Only their own: the login comes from the cookie, never from the form.
/// The page comes back in the new look with a confirmation. Reached from the side menu, which is the phone's drawer.
/// </summary>
[RequireTenant]
[RequireSignedIn]
[Route("admin/look")]
public sealed class OwnLookController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    public const string Path = "/admin/look";

    /// <summary>The person's own password, the other thing of their own they change (ADR 0077); the ChangePassword slice owns it.</summary>
    public const string PasswordPath = "/account/password";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (OwnLogin() is not { } userId)
        {
            return NotFound();
        }

        return View(new OwnLookViewModel(await dispatcher.SendAsync(new GetOwnLookQuery(userId), cancellationToken), TakeFlash(), null));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(string? look, CancellationToken cancellationToken)
    {
        if (OwnLogin() is not { } userId)
        {
            return NotFound();
        }

        try
        {
            if (!await dispatcher.SendAsync(new SaveOwnLookCommand(userId, look), cancellationToken))
            {
                return NotFound();
            }
        }
        catch (ValidationException ex)
        {
            var current = await dispatcher.SendAsync(new GetOwnLookQuery(userId), cancellationToken);
            return View(new OwnLookViewModel(current, null, string.Join(" ", ex.Errors.Select(e => e.ErrorMessage))));
        }

        _ = Looks.TryParse(look, out var saved);
        SetFlash(localizer[OwnLookViewModel.SavedKey(saved)]);
        return Redirect(Path);
    }

    /// <summary>The signed-in login's id; [RequireSignedIn] has already admitted only a login of this salon.</summary>
    private Guid? OwnLogin() => Guid.TryParse(User.FindFirst(UserClaimTypes.Subject)?.Value, out var userId) ? userId : null;
}

/// <param name="Look">The look chosen now.</param>
/// <param name="Flash">The confirmation of a save the page redirected back from.</param>
/// <param name="Error">A refused save, already localized.</param>
public sealed record OwnLookViewModel(Look Look, string? Flash, string? Error)
{
    /// <summary>The looks on offer, in order: the posted word, the resource keys of its name and hint, and whether it is chosen.</summary>
    public IEnumerable<(string Value, string NameKey, string HintKey, bool Chosen)> Choices
        => Looks.All.Select(look => look switch
        {
            Look.Dark => (Looks.DarkValue, "Identity.Look.Dark", "Identity.Look.Dark.Hint", look == Look),
            Look.SameAsDevice => (Looks.SameAsDeviceValue, "Identity.Look.Device", "Identity.Look.Device.Hint", look == Look),
            _ => (Looks.LightValue, "Identity.Look.Light", "Identity.Look.Light.Hint", look == Look),
        });

    /// <summary>The confirmation that names what was saved.</summary>
    public static string SavedKey(Look look) => look switch
    {
        Look.Dark => "Identity.Look.Saved.Dark",
        Look.SameAsDevice => "Identity.Look.Saved.Device",
        _ => "Identity.Look.Saved.Light",
    };
}