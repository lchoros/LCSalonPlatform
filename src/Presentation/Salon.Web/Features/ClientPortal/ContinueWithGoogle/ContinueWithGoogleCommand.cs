using Salon.Core.Cqrs;
using Salon.Services.ClientPortal;
using Salon.Web.Framework.ClientPortal;

namespace Salon.Web.Features.ClientPortal.ContinueWithGoogle;

/// <summary>An account whose address Google answers for (ADR 0163): the card to sign in, or a proof for the page that asks the rest.</summary>
public sealed record ContinueWithGoogleCommand(GoogleAccount Account) : ICommand<AcceptedAddress>
{
    /// <summary>Keeps the person out of any log line that prints the request.</summary>
    public override string ToString() => nameof(ContinueWithGoogleCommand);
}

public sealed class ContinueWithGoogleHandler(IClientPasswordService service) : IRequestHandler<ContinueWithGoogleCommand, AcceptedAddress>
{
    public Task<AcceptedAddress> HandleAsync(ContinueWithGoogleCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Account.IsProven)
        {
            throw new ArgumentException("Google does not answer for this address: a code has to prove it.", nameof(request));
        }

        return service.AcceptAsync(request.Account.Email, request.Account.FirstName, request.Account.LastName, cancellationToken);
    }
}