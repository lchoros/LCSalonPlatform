using System.Net.Mail;
using FluentValidation;
using Salon.Core.Identity;
using Salon.Services.Localization;

namespace Salon.Web.Features.Identity.RequestSignUpLink;

/// <summary>Only the shape of the address: whether anybody signs in with it is nobody's business here (ADR 0169).</summary>
public sealed class RequestSignUpLinkValidator : AbstractValidator<RequestSignUpLinkCommand>
{
    public RequestSignUpLinkValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Email)
            .Must(email => !string.IsNullOrWhiteSpace(email))
            .WithMessage(_ => localizer["Identity.SignUp.Validation.EmailRequired"])
            .Must(email => string.IsNullOrWhiteSpace(email) || (email.Trim().Length <= User.EmailMaxLength && IsEmail(email.Trim())))
            .WithMessage(_ => localizer["Identity.SignUp.Validation.EmailInvalid"]);
    }

    /// <summary>A plain address only: "Anna &lt;anna@example.com&gt;" parses but is not what the field asks for.</summary>
    private static bool IsEmail(string candidate)
        => !candidate.Any(char.IsWhiteSpace) && MailAddress.TryCreate(candidate, out var address) && string.Equals(address.Address, candidate, StringComparison.Ordinal);
}