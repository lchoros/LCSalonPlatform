using FluentValidation;
using Salon.Core.Booking;
using Salon.Core.Clients;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Services.Localization;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.ClientPortal.ChoosePassword;

/// <summary>What to ask somebody who proved their address (ADR 0159); null when the proof is spent or too old. A query.</summary>
public sealed record PasswordFormQuery(ClientAccountProof Proof) : IQuery<ClientPasswordForm?>;

public sealed class PasswordFormHandler(IClientPasswordService service) : IRequestHandler<PasswordFormQuery, ClientPasswordForm?>
{
    public Task<ClientPasswordForm?> HandleAsync(PasswordFormQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return service.FindFormAsync(request.Proof, cancellationToken);
    }
}

/// <summary>The chosen password, with the name and number of somebody new.</summary>
public sealed record ChoosePasswordCommand(ClientAccountProof Proof, string? Password, string? FirstName, string? LastName, string? Phone) : ICommand<ClientPasswordResult>
{
    /// <summary>Keeps the password and the person out of any log line that prints the request.</summary>
    public override string ToString() => nameof(ChoosePasswordCommand);
}

/// <summary>The name and the number are checked only when the form asks for them; reading a number depends on the salon's country.</summary>
public sealed class ChoosePasswordValidator : AbstractValidator<ChoosePasswordCommand>
{
    public ChoosePasswordValidator(IClientPasswordService service, ITenantContext tenantContext, ITenantLookup tenantLookup, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(tenantLookup);
        ArgumentNullException.ThrowIfNull(localizer);

        // Somebody Google vouched for has nothing to type here (ADR 0163).
        RuleFor(c => c.Password)
            .Must(p => p?.Length >= ClientPasswordRules.MinLength)
            .WithMessage(_ => localizer.Format("ClientPortal.Password.Validation.TooShort", ClientPasswordRules.MinLength))
            .Must(p => p is null || p.Length <= ClientPasswordRules.MaxLength)
            .WithMessage(_ => localizer.Format("ClientPortal.Password.Validation.TooLong", ClientPasswordRules.MaxLength))
            .When(c => !c.Proof.WithoutPassword);

        RuleFor(c => c).CustomAsync(async (command, context, cancellationToken) =>
        {
            if (await service.FindFormAsync(command.Proof, cancellationToken) is not { } form)
            {
                return;
            }

            if (form.AsksName)
            {
                CheckName(context, nameof(command.FirstName), command.FirstName, "Booking.Public.Validation.FirstNameRequired");
                CheckName(context, nameof(command.LastName), command.LastName, "Booking.Public.Validation.LastNameRequired");
            }

            if (form.AsksPhone)
            {
                var tenant = tenantContext.TenantId is { } tenantId ? await tenantLookup.FindByIdAsync(tenantId, cancellationToken) : null;
                if (string.IsNullOrWhiteSpace(command.Phone))
                {
                    context.AddFailure(nameof(command.Phone), localizer["Booking.Public.Validation.PhoneRequired"]);
                }
                else if (!PhoneNumber.TryNormalise(command.Phone, tenant?.Currency, out _))
                {
                    context.AddFailure(nameof(command.Phone), localizer["Booking.Public.Validation.PhoneInvalid"]);
                }
            }
        });

        void CheckName(ValidationContext<ChoosePasswordCommand> context, string field, string? typed, string requiredKey)
        {
            if (string.IsNullOrWhiteSpace(typed))
            {
                context.AddFailure(field, localizer[requiredKey]);
            }
            else if (!ClientName.TryNormalise(typed, out _))
            {
                context.AddFailure(field, localizer.Format("Booking.Public.Validation.NameTooLong", Client.NameMaxLength));
            }
        }
    }
}

public sealed class ChoosePasswordHandler(IClientPasswordService service) : IRequestHandler<ChoosePasswordCommand, ClientPasswordResult>
{
    public Task<ClientPasswordResult> HandleAsync(ChoosePasswordCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ClientName.TryNormalise(request.FirstName, out var firstName);
        ClientName.TryNormalise(request.LastName, out var lastName);
        return service.SetAsync(request.Proof, new ClientPasswordChoice(request.Proof.WithoutPassword ? null : request.Password!, firstName, lastName, request.Phone), cancellationToken);
    }
}

/// <summary>What the page of the texted code shows; null when the id is not this salon's. A query.</summary>
public sealed record PendingAccountPhoneQuery(Guid Id) : IQuery<PendingAccountCode?>;

public sealed class PendingAccountPhoneHandler(IClientPasswordService service) : IRequestHandler<PendingAccountPhoneQuery, PendingAccountCode?>
{
    public Task<PendingAccountCode?> HandleAsync(PendingAccountPhoneQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return service.FindCodeAsync(request.Id, CodeChannel.Text, cancellationToken);
    }
}

/// <summary>The six digits from the text. A command: a wrong code is counted on the row.</summary>
public sealed record ProveAccountPhoneCommand(Guid Id, string? Code) : ICommand<AccountCodeCheck>
{
    /// <summary>Keeps the code out of any log line that prints the request.</summary>
    public override string ToString() => $"{nameof(ProveAccountPhoneCommand)} {{ Id = {Id} }}";
}

/// <summary>Only the shape: anything but six digits is asked for again without counting an attempt.</summary>
public sealed class ProveAccountPhoneValidator : AbstractValidator<ProveAccountPhoneCommand>
{
    public ProveAccountPhoneValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.Code)
            .Must(code => PhoneVerificationRules.TryNormaliseCode(code, out _))
            .WithMessage(_ => localizer["Booking.Public.Validation.CodeInvalid"]);
    }
}

public sealed class ProveAccountPhoneHandler(IClientPasswordService service) : IRequestHandler<ProveAccountPhoneCommand, AccountCodeCheck>
{
    public Task<AccountCodeCheck> HandleAsync(ProveAccountPhoneCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return service.VerifyAsync(request.Id, CodeChannel.Text, request.Code, cancellationToken);
    }
}