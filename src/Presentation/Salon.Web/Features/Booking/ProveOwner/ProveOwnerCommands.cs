using FluentValidation;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Services.Localization;

namespace Salon.Web.Features.Booking.ProveOwner;

/// <summary>What may be said to somebody who opened a visit's link (ADR 0154). A query.</summary>
public sealed record VisitOwnerQuery(string Token) : IQuery<VisitOwnerPrompt>
{
    /// <summary>The token stays out of log lines.</summary>
    public override string ToString() => nameof(VisitOwnerQuery);
}

public sealed class VisitOwnerQueryHandler(IVisitOwnerService owners) : IRequestHandler<VisitOwnerQuery, VisitOwnerPrompt>
{
    public Task<VisitOwnerPrompt> HandleAsync(VisitOwnerQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return owners.FindAsync(request.Token, cancellationToken);
    }
}

/// <summary>"Send me a code": to the contact on the visit's card. Null when none can be sent.</summary>
public sealed record SendOwnerCodeCommand(string Token) : ICommand<Guid?>
{
    public override string ToString() => nameof(SendOwnerCodeCommand);
}

public sealed class SendOwnerCodeHandler(IVisitOwnerService owners) : IRequestHandler<SendOwnerCodeCommand, Guid?>
{
    public Task<Guid?> HandleAsync(SendOwnerCodeCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return owners.RequestCodeAsync(request.Token, cancellationToken);
    }
}

/// <summary>"Send again" (ADR 0166), to the contact the first code went to while the card still has it.</summary>
public sealed record SendOwnerCodeAgainCommand(string Token, Guid Id) : ICommand<CodeAgainOutcome>
{
    public override string ToString() => $"{nameof(SendOwnerCodeAgainCommand)} {{ Id = {Id} }}";
}

public sealed class SendOwnerCodeAgainHandler(IVisitOwnerService owners) : IRequestHandler<SendOwnerCodeAgainCommand, CodeAgainOutcome>
{
    public Task<CodeAgainOutcome> HandleAsync(SendOwnerCodeAgainCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return owners.SendCodeAgainAsync(request.Token, request.Id, cancellationToken);
    }
}

/// <summary>What the code page shows; null when the id is not a code for this visit. A query.</summary>
public sealed record PendingOwnerQuery(string Token, Guid Id) : IQuery<PendingVisitOwner?>
{
    public override string ToString() => $"{nameof(PendingOwnerQuery)} {{ Id = {Id} }}";
}

public sealed class PendingOwnerHandler(IVisitOwnerService owners) : IRequestHandler<PendingOwnerQuery, PendingVisitOwner?>
{
    public Task<PendingVisitOwner?> HandleAsync(PendingOwnerQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return owners.FindPendingAsync(request.Token, request.Id, cancellationToken);
    }
}

/// <summary>The six digits. A command: a wrong code is counted on the row.</summary>
public sealed record ProveOwnerCommand(string Token, Guid Id, string? Code) : ICommand<VisitOwnerProof>
{
    /// <summary>Keeps the token and the code out of any log line that prints the request.</summary>
    public override string ToString() => $"{nameof(ProveOwnerCommand)} {{ Id = {Id} }}";
}

/// <summary>Only the shape: anything but six digits is asked for again without counting an attempt.</summary>
public sealed class ProveOwnerValidator : AbstractValidator<ProveOwnerCommand>
{
    public ProveOwnerValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Code)
            .Must(code => PhoneVerificationRules.TryNormaliseCode(code, out _))
            .WithMessage(_ => localizer["Booking.Public.Validation.CodeInvalid"]);
    }
}

public sealed class ProveOwnerHandler(IVisitOwnerService owners) : IRequestHandler<ProveOwnerCommand, VisitOwnerProof>
{
    public Task<VisitOwnerProof> HandleAsync(ProveOwnerCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return owners.VerifyAsync(request.Token, request.Id, request.Code, cancellationToken);
    }
}