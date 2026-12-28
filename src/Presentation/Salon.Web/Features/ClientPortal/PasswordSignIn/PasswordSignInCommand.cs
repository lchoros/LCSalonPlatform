using FluentValidation;
using Salon.Core.Cqrs;
using Salon.Services.Clients;
using Salon.Services.ClientPortal;
using Salon.Services.Localization;

namespace Salon.Web.Features.ClientPortal.PasswordSignIn;

/// <summary>
/// An email address and a password (ADR 0159). A wrong pair is an answer and not an exception, so that the counted try
/// is committed with it.
/// </summary>
public sealed record PasswordSignInCommand(string? Email, string? Password) : ICommand<ClientLoginAttempt>
{
    /// <summary>Keeps both out of any log line that prints the request.</summary>
    public override string ToString() => nameof(PasswordSignInCommand);
}

/// <summary>Only the shape: nothing here depends on whether anybody has the address.</summary>
public sealed class PasswordSignInValidator : AbstractValidator<PasswordSignInCommand>
{
    public PasswordSignInValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Email)
            .Must(email => EmailAddress.TryNormalise(email, out var address) && address is not null)
            .WithMessage(_ => localizer["Booking.Public.Validation.EmailInvalid"]);
        RuleFor(c => c.Password)
            .NotEmpty()
            .WithMessage(_ => localizer["ClientPortal.Password.Validation.Required"]);
    }
}

public sealed class PasswordSignInHandler(IClientLoginService logins) : IRequestHandler<PasswordSignInCommand, ClientLoginAttempt>
{
    public Task<ClientLoginAttempt> HandleAsync(PasswordSignInCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return logins.SignInAsync(request.Email, request.Password, cancellationToken);
    }
}
