using FluentValidation;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Services.Clients;
using Salon.Services.Localization;

namespace Salon.Web.Features.Booking.GetStarted;

/// <summary>The email address of somebody who is booking (ADR 0153): a code goes to it. Null when the service is not offered.</summary>
public sealed record AskEmailCommand(Guid ServiceId, string? Email) : ICommand<Guid?>
{
    /// <summary>Keeps the address out of any log line that prints the request.</summary>
    public override string ToString() => $"{nameof(AskEmailCommand)} {{ ServiceId = {ServiceId} }}";
}

public sealed class AskEmailValidator : AbstractValidator<AskEmailCommand>
{
    public AskEmailValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Email)
            .Must(email => EmailAddress.TryNormalise(email, out var address) && address is not null)
            .WithMessage(_ => localizer["Booking.Public.Validation.EmailInvalid"]);
    }
}

public sealed class AskEmailHandler(IBookingEmailProofService proofs) : IRequestHandler<AskEmailCommand, Guid?>
{
    public Task<Guid?> HandleAsync(AskEmailCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return proofs.RequestCodeAsync(request.ServiceId, request.Email, cancellationToken);
    }
}

/// <summary>What the code page shows; null when the id is not this salon's. A query.</summary>
public sealed record PendingEmailQuery(Guid Id) : IQuery<PendingEmailProof?>;

public sealed class PendingEmailHandler(IBookingEmailProofService proofs) : IRequestHandler<PendingEmailQuery, PendingEmailProof?>
{
    public Task<PendingEmailProof?> HandleAsync(PendingEmailQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return proofs.FindAsync(request.Id, cancellationToken);
    }
}

/// <summary>The six digits from the email. A command: a wrong code is counted on the row.</summary>
public sealed record ProveEmailCommand(Guid Id, string? Code) : ICommand<EmailProof>
{
    /// <summary>Keeps the code out of any log line that prints the request.</summary>
    public override string ToString() => $"{nameof(ProveEmailCommand)} {{ Id = {Id} }}";
}

/// <summary>Only the shape: anything but six digits is asked for again without counting an attempt.</summary>
public sealed class ProveEmailValidator : AbstractValidator<ProveEmailCommand>
{
    public ProveEmailValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Code)
            .Must(code => PhoneVerificationRules.TryNormaliseCode(code, out _))
            .WithMessage(_ => localizer["Booking.Public.Validation.CodeInvalid"]);
    }
}

public sealed class ProveEmailHandler(IBookingEmailProofService proofs) : IRequestHandler<ProveEmailCommand, EmailProof>
{
    public Task<EmailProof> HandleAsync(ProveEmailCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return proofs.VerifyAsync(request.Id, request.Code, cancellationToken);
    }
}