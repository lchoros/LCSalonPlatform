using FluentValidation;
using Salon.Core.Cqrs;
using Salon.Core.Tenancy;
using Salon.Services.ClientPortal;
using Salon.Services.Localization;
using Salon.Services.Tenancy;

namespace Salon.Web.Features.ClientPortal.RequestLink;

/// <summary>
/// Asking for the personal link to "My bookings" (ADR 0113): the email address or mobile number a client books with.
/// The answer is the same whoever typed what; an email goes out only to a client this salon knows.
/// </summary>
/// <param name="ReturnPath">The step of a booking the link leads back to (ADR 0140); the controller has held it to the booking flow.</param>
public sealed record RequestLinkCommand(string? EmailOrPhone, string? ReturnPath = null) : ICommand<bool>
{
    /// <summary>Keeps what was typed out of any log line that prints the request.</summary>
    public override string ToString() => nameof(RequestLinkCommand);
}

/// <summary>
/// Only whether the text can be read as an address or a number: reading a number depends on the salon's country, so
/// the rule looks at the tenant. It says nothing about whether anybody has it.
/// </summary>
public sealed class RequestLinkValidator : AbstractValidator<RequestLinkCommand>
{
    public RequestLinkValidator(ITenantContext tenantContext, ITenantLookup tenantLookup, ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(tenantLookup);
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.EmailOrPhone)
            .Must(typed => !string.IsNullOrWhiteSpace(typed))
            .WithMessage(_ => localizer["ClientPortal.Link.Required"]);

        RuleFor(c => c.EmailOrPhone)
            .MustAsync(async (typed, cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(typed))
                {
                    return true;
                }

                var tenant = tenantContext.TenantId is { } tenantId ? await tenantLookup.FindByIdAsync(tenantId, cancellationToken) : null;
                return LinkRequestContact.TryRead(typed, tenant?.Currency, out _, out _);
            })
            .WithMessage(_ => localizer["ClientPortal.Link.Unreadable"]);
    }
}

/// <summary>Runs inside the pipeline's transaction: the link row is kept with the email that carries it.</summary>
public sealed class RequestLinkHandler(IClientAccessLinkService links) : IRequestHandler<RequestLinkCommand, bool>
{
    public async Task<bool> HandleAsync(RequestLinkCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await links.RequestAsync(request.EmailOrPhone, request.ReturnPath, cancellationToken);

        // Nothing to tell: the page says the same whether or not anybody matched.
        return true;
    }
}