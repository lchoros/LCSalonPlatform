using Salon.Core.Cqrs;
using Salon.Services.ClientPortal;

namespace Salon.Web.Features.ClientPortal.OpenLink;

/// <summary>
/// Opening a personal link (ADR 0113): the card it signs in as, or null for a link that does not open. A command,
/// because its use is written: the link lasts from its last use.
/// </summary>
/// <param name="Token">The secret from the address; never logged, and only its hash is looked up.</param>
public sealed record OpenLinkCommand(string? Token) : ICommand<Guid?>
{
    /// <summary>Keeps the secret out of any log line that prints the request.</summary>
    public override string ToString() => nameof(OpenLinkCommand);
}

public sealed class OpenLinkHandler(IClientAccessLinkService links) : IRequestHandler<OpenLinkCommand, Guid?>
{
    public Task<Guid?> HandleAsync(OpenLinkCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return links.OpenAsync(request.Token, cancellationToken);
    }
}