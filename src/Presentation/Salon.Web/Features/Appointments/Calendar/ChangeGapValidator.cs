using FluentValidation;
using Salon.Core.Appointments;
using Salon.Services.Localization;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>Input rule for <see cref="ChangeGapCommand"/>: a length the card offers (ADR 0135 step 5).</summary>
public sealed class ChangeGapValidator : AbstractValidator<ChangeGapCommand>
{
    public ChangeGapValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Minutes)
            .Must(minutes => minutes is { } value && AppointmentGapRules.IsLengthAllowed(value))
            .WithMessage(_ => localizer["Appointments.Calendar.Gap.Validation.Minutes"]);
    }
}