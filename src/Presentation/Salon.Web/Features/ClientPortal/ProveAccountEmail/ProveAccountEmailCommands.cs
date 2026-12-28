using FluentValidation;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Services.Localization;

namespace Salon.Web.Features.ClientPortal.ProveAccountEmail;

/// <summary>The address of somebody making an account or choosing a new password (ADR 0159): a code goes to it, whoever it is.</summary>
public sealed record AskAccountEmailCommand(string? Email) : ICommand<Guid>
{
    /// <summary>Keeps the address out of any log line that prints the request.</summary>
    public override string ToString() => nameof(AskAccountEmailCommand);
}

public sealed class AskAccountEmailValidator : AbstractValidator<AskAccountEmailCommand>
{
    public AskAccountEmailValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Email)
            .Must(email => EmailAddress.TryNormalise(email, out var address) && address is not null)
            .WithMessage(_ => localizer["Booking.Public.Validation.EmailInvalid"]);
    }
}

public sealed class AskAccountEmailHandler(IClientPasswordService service) : IRequestHandler<AskAccountEmailCommand, Guid>
{
    public Task<Guid> HandleAsync(AskAccountEmailCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return service.RequestCodeAsync(request.Email, cancellationToken);
    }
}

/// <summary>What the code page shows; null when the id is not this salon's. A query.</summary>
public sealed record PendingAccountEmailQuery(Guid Id) : IQuery<PendingAccountCode?>;

public sealed class PendingAccountEmailHandler(IClientPasswordService service) : IRequestHandler<PendingAccountEmailQuery, PendingAccountCode?>
{
    public Task<PendingAccountCode?> HandleAsync(PendingAccountEmailQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return service.FindCodeAsync(request.Id, CodeChannel.Email, cancellationToken);
    }
}

/// <summary>The six digits from the email. A command: a wrong code is counted on the row.</summary>
public sealed record ProveAccountEmailCommand(Guid Id, string? Code) : ICommand<AccountCodeCheck>
{
    /// <summary>Keeps the code out of any log line that prints the request.</summary>
    public override string ToString() => $"{nameof(ProveAccountEmailCommand)} {{ Id = {Id} }}";
}

/// <summary>Only the shape: anything but six digits is asked for again without counting an attempt.</summary>
public sealed class ProveAccountEmailValidator : AbstractValidator<ProveAccountEmailCommand>
{
    public ProveAccountEmailValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Code)
            .Must(code => PhoneVerificationRules.TryNormaliseCode(code, out _))
            .WithMessage(_ => localizer["Booking.Public.Validation.CodeInvalid"]);
    }
}

public sealed class ProveAccountEmailHandler(IClientPasswordService service) : IRequestHandler<ProveAccountEmailCommand, AccountCodeCheck>
{
    public Task<AccountCodeCheck> HandleAsync(ProveAccountEmailCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return service.VerifyAsync(request.Id, CodeChannel.Email, request.Code, cancellationToken);
    }
}
