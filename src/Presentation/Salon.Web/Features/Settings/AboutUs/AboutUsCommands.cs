using FluentValidation;
using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Services.Localization;
using Salon.Services.Settings;

namespace Salon.Web.Features.Settings.AboutUs;

/// <summary>What the "About us" page says, as the form shows it (ADR 0108); all empty until the owner writes something.</summary>
public sealed record GetAboutUsQuery : IQuery<SaveAboutUsCommand>;

/// <summary>
/// The form as posted: a short intro in plain text, the facilities ticked and one link to the salon's page on a social
/// network. <see cref="SaveAboutUsValidator"/> holds the rules.
/// </summary>
/// <param name="Amenities">One entry per tick; each must be a single facility of <see cref="AboutRules.All"/>.</param>
public sealed record SaveAboutUsCommand(string? Intro, IReadOnlyList<Amenities>? Amenities, string? SocialLink) : ICommand<bool>
{
    public static SaveAboutUsCommand From(AboutSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new SaveAboutUsCommand(settings.Intro, AboutRules.Ticked(settings.Amenities), settings.SocialLink);
    }

    /// <summary>The ticks as one value, as they are stored.</summary>
    public Amenities Ticked => (Amenities ?? []).Aggregate(Core.Settings.Amenities.None, (all, one) => all | one);
}

public sealed class SaveAboutUsValidator : AbstractValidator<SaveAboutUsCommand>
{
    public SaveAboutUsValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Intro)
            .Cascade(CascadeMode.Stop)
            .Must(intro => AboutRules.NormalizeIntro(intro) is not { } text || text.Length <= AboutRules.IntroMaxLength)
            .WithMessage(_ => localizer.Format("Settings.AboutUs.Validation.IntroTooLong", AboutRules.IntroMaxLength))
            .Must(intro => !AboutRules.HasTags(intro))
            .WithMessage(_ => localizer["Settings.AboutUs.Validation.IntroTags"]);

        RuleFor(c => c.Amenities)
            .Must(ticks => (ticks ?? []).All(AboutRules.All.Contains))
            .WithMessage(_ => localizer["Settings.AboutUs.Validation.Amenity"]);

        RuleFor(c => c.SocialLink)
            .Must(link => string.IsNullOrWhiteSpace(link) || AboutRules.IsSocialLink(link))
            .WithMessage(_ => localizer["Settings.AboutUs.Validation.SocialLink"]);
    }
}

public sealed class GetAboutUsHandler(ISettingService settings) : IRequestHandler<GetAboutUsQuery, SaveAboutUsCommand>
{
    public async Task<SaveAboutUsCommand> HandleAsync(GetAboutUsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SaveAboutUsCommand.From(await settings.LoadAsync<AboutSettings>(cancellationToken));
    }
}

public sealed class SaveAboutUsHandler(ISettingService settings) : IRequestHandler<SaveAboutUsCommand, bool>
{
    public async Task<bool> HandleAsync(SaveAboutUsCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The validator has run in the pipeline. Load first: a property this form does not show keeps its value.
        var current = await settings.LoadAsync<AboutSettings>(cancellationToken);
        current.Intro = AboutRules.NormalizeIntro(request.Intro);
        current.Amenities = request.Ticked;
        current.SocialLink = string.IsNullOrWhiteSpace(request.SocialLink) ? null : request.SocialLink.Trim();
        await settings.SaveAsync(current, cancellationToken);
        return true;
    }
}