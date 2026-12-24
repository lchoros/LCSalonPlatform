using FluentValidation;
using Salon.Core.Settings;
using Salon.Services.Booking;
using Salon.Services.Localization;
using Salon.Services.Settings;

namespace Salon.Web.Framework.Booking.Details;

/// <summary>
/// While text codes are off (ADR 0149) the code goes to the email address, so a salon that asks for a code needs one on
/// the form. It reads the salon's settings and the host's flag, so it is kept apart from <see cref="StartBookingValidator"/>.
/// </summary>
public sealed class StartBookingEmailValidator : AbstractValidator<StartBookingCommand>
{
    public StartBookingEmailValidator(ISettingService settings, ITextCodeAvailability textCodes, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(textCodes);
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Email)
            .MustAsync(async (email, cancellationToken) => !string.IsNullOrWhiteSpace(email) || textCodes.IsOn || !(await settings.LoadAsync<BookingSettings>(cancellationToken)).RequireSmsVerification)
            .WithMessage(_ => localizer["Booking.Public.Validation.EmailRequiredForCode"]);
    }
}