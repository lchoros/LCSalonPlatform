using System.Net;
using Microsoft.Extensions.Logging;
using Salon.Core.Cqrs;
using Salon.Core.Messaging;
using Salon.Services.Localization;
using Salon.Services.Notifications;
using Salon.Web.Framework.Identity;

namespace Salon.Web.Features.Identity.RequestSignUpLink;

/// <summary>
/// Sends the link, in the language of the page it was asked on: there is no salon yet to have one (ADR 0169). It never
/// looks for a login with that address, so neither the answer nor the time it takes can tell. The log gets no address.
/// </summary>
public sealed class RequestSignUpLinkHandler(
    ISignUpLinks links,
    ISignUpEmailLimit limit,
    IPublicUrlBuilder urls,
    IEmailSender mail,
    ILocalizationService localizer,
    ILogger<RequestSignUpLinkHandler> logger) : IRequestHandler<RequestSignUpLinkCommand, SignUpLinkRequested>
{
    public async Task<SignUpLinkRequested> HandleAsync(RequestSignUpLinkCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var email = request.Email.Trim().ToLowerInvariant();
        if (!limit.TryTake(email))
        {
            logger.LogWarning("Sign-up link not sent: this address had {Count} in the last hour", SignUpEmailLimit.MaxLinksPerWindow);
            return new SignUpLinkRequested();
        }

        try
        {
            await mail.SendAsync(Compose(email), cancellationToken);
            logger.LogInformation("Sign-up link emailed");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only the kind of failure: a mail server's answer often repeats the address.
            logger.LogError("Sign-up link could not be emailed: {Failure}", ex.GetType().Name);
        }

        return new SignUpLinkRequested();
    }

    private EmailMessage Compose(string email)
    {
        var address = $"{urls.PlatformUrl(SalonAuthenticationDefaults.SignUpFormPath)}?token={links.Create(email)}";
        var lead = localizer["Identity.SignUp.Email.Lead"];
        var expiry = localizer["Identity.SignUp.Email.Expiry"];
        var ignore = localizer["Identity.SignUp.Email.Ignore"];
        return new EmailMessage(
            email,
            localizer["Identity.SignUp.Email.Subject"],
            $"<p>{WebUtility.HtmlEncode(lead)}</p><p><a href=\"{WebUtility.HtmlEncode(address)}\">{WebUtility.HtmlEncode(address)}</a></p><p>{WebUtility.HtmlEncode(expiry)}<br>{WebUtility.HtmlEncode(ignore)}</p>",
            $"{lead}\n\n{address}\n\n{expiry}\n{ignore}");
    }
}