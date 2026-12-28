using FluentValidation;
using Salon.Core.Cqrs;
using Salon.Core.Payments;
using Salon.Services.Localization;
using Salon.Services.Payments;

namespace Salon.Web.Features.Payments.MoneyToGiveBack;

/// <summary>The salon keeps the money a client asked for after a late cancellation (ADR 0173). A command: one transaction.</summary>
/// <param name="Note">What the client is told; nothing is fine.</param>
public sealed record KeepMoneyCommand(Guid AppointmentId, string? Note, Guid? ByUserId) : ICommand<KeepMoneyOutcome>
{
    /// <summary>Keeps the salon's words out of any log line that prints the command.</summary>
    public override string ToString() => $"{nameof(KeepMoneyCommand)} {{ AppointmentId = {AppointmentId} }}";
}

public sealed class KeepMoneyValidator : AbstractValidator<KeepMoneyCommand>
{
    public KeepMoneyValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        RuleFor(c => c.Note)
            .Must(note => note is null || note.Trim().Length <= MoneyBackRequest.TextMaxLength)
            .WithMessage(_ => localizer.Format("Payments.Fee.Validation.ReasonTooLong", MoneyBackRequest.TextMaxLength));
    }
}

public sealed class KeepMoneyHandler(IMoneyBackService moneyBack) : IRequestHandler<KeepMoneyCommand, KeepMoneyOutcome>
{
    public Task<KeepMoneyOutcome> HandleAsync(KeepMoneyCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return moneyBack.KeepAsync(request.AppointmentId, request.Note, request.ByUserId, cancellationToken);
    }
}