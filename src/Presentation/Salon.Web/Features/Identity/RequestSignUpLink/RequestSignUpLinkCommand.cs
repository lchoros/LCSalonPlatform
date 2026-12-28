using Salon.Core.Cqrs;

namespace Salon.Web.Features.Identity.RequestSignUpLink;

/// <summary>
/// Emails the link that starts a salon (ADR 0169). A plain request, not an <see cref="ICommand{TResult}"/>: it writes
/// nothing to the database, so no transaction waits for the mail server.
/// </summary>
/// <param name="Email">As typed; the validator holds the rule.</param>
public sealed record RequestSignUpLinkCommand(string Email) : IRequest<SignUpLinkRequested>, IPlatformRequest
{
    /// <summary>Keeps the address out of any log line that prints the record.</summary>
    public override string ToString() => nameof(RequestSignUpLinkCommand);
}

/// <summary>The one answer there is: it does not say whether an email went, so no caller can tell the visitor.</summary>
public sealed record SignUpLinkRequested;