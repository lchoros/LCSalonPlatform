using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Salon.Core.Messaging;
using Salon.Data;
using Salon.Services.Locations;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Services.Tenancy;

namespace Salon.Services.ClientPortal;

/// <summary>Tells a client that their password was changed (ADR 0159), so that they notice when it was not them.</summary>
internal interface IClientPasswordChangedEmail
{
    /// <summary>Never throws for a provider that fails: the password is changed already, and the client must not be told otherwise.</summary>
    Task SendAsync(TenantInfo tenant, Guid clientId, string address);
}

internal sealed class ClientPasswordChangedEmail(
    SalonDbContext db,
    IMessageTemplateService templates,
    ILocationService locations,
    IEmailSender emails,
    IClientEmailHtml html,
    ILogger<ClientPasswordChangedEmail> logger) : IClientPasswordChangedEmail
{
    public async Task SendAsync(TenantInfo tenant, Guid clientId, string address)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        // No cancellation: whoever changed the password could close the page and so keep its owner from hearing of it.
        try
        {
            var firstName = await db.Clients.Where(c => c.Id == clientId).Select(c => c.FirstName).FirstAsync().ConfigureAwait(false);
            var tokens = MessageTokens.Empty.Add("SalonName", tenant.Name).Add("ClientFirstName", firstName);
            var rendered = await templates.RenderAsync(MessageTemplateCatalog.ClientPortalPasswordChanged, MessageChannel.Email, tenant.Culture, tokens).ConfigureAwait(false);
            var body = AppointmentNotifier.WithFooter(rendered.Body, tenant.Name, await locations.GetMainAsync().ConfigureAwait(false));
            await emails.SendAsync(new EmailMessage(address, rendered.Subject ?? tenant.Name, await html.ToHtmlAsync(body, tenant).ConfigureAwait(false), body)).ConfigureAwait(false);
            logger.LogInformation("Client {ClientId} of tenant {TenantId} was told that their password changed", clientId, tenant.Id);
        }
        catch (Exception ex)
        {
            // The type only: a provider's message may carry the address.
            logger.LogWarning("Client {ClientId} of tenant {TenantId} could not be told that their password changed: {ErrorType}", clientId, tenant.Id, ex.GetType().Name);
        }
    }
}
