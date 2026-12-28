using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Clients;
using Salon.Core.Messaging;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Locations;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.ClientPortal;

/// <summary>
/// ADR 0113. A link is made, hashed and checked by <see cref="ClientAccessLinkRules"/>; this service only stores rows,
/// builds addresses and sends the email that was asked for. Log lines carry ids, kinds and outcomes: never the secret,
/// its hash, an address, a number or a name.
/// </summary>
internal sealed class ClientAccessLinkService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClientPortalAvailability availability,
    IPublicUrlBuilder urls,
    IMessageTemplateService templates,
    ISettingService settings,
    ILocationService locations,
    IEmailSender email,
    IClientEmailHtml html,
    IClock clock,
    ILogger<ClientAccessLinkService> logger) : IClientAccessLinkService
{
    public async Task<string?> IssueForMessageAsync(Guid clientId, MessageChannel channel, CancellationToken cancellationToken = default)
    {
        if (!availability.IsOn)
        {
            return null;
        }

        var tenant = await TenantAsync(cancellationToken).ConfigureAwait(false);
        if (!await CanSignInAsync(clientId, cancellationToken).ConfigureAwait(false))
        {
            logger.LogInformation("No personal link for client {ClientId} of tenant {TenantId}: the card cannot sign in", clientId, tenant.Id);
            return null;
        }

        // The link opens the card. A number nobody proved may be somebody else's (ADR 0155): the text goes without it.
        if (channel == MessageChannel.Sms && await db.Clients.AsNoTracking().AnyAsync(c => c.Id == clientId && c.PhoneUnproven, cancellationToken).ConfigureAwait(false))
        {
            logger.LogInformation("No personal link texted to client {ClientId} of tenant {TenantId}: the number is not proven", clientId, tenant.Id);
            return null;
        }

        var token = await AddAsync(tenant.Id, clientId, ClientAccessLinkKind.InMessage, cancellationToken).ConfigureAwait(false);
        return urls.SalonUrl(tenant.Slug, channel == MessageChannel.Sms ? ClientAccessLinkPaths.ShortPath(token) : ClientAccessLinkPaths.LinkPath(token));
    }

    public async Task RequestAsync(string? emailOrPhone, string? returnPath = null, CancellationToken cancellationToken = default)
    {
        if (!availability.IsOn)
        {
            return;
        }

        var tenant = await TenantAsync(cancellationToken).ConfigureAwait(false);
        var card = await FindCardAsync(emailOrPhone, tenant.Currency, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        var askedLately = card is null
            ? 0
            : await db.ClientAccessLinks.CountAsync(l => l.ClientId == card.Id && l.Kind == ClientAccessLinkKind.Asked && l.CreatedAt > now - ClientAccessLinkRules.AskedWindow, cancellationToken).ConfigureAwait(false);
        var emailsOn = (await settings.LoadAsync<NotificationSettings>(cancellationToken).ConfigureAwait(false)).EmailEnabled;
        var delivery = ClientAccessLinkRules.Delivery(card is not null, card?.Email is not null, card?.Phone is not null, emailsOn, askedLately);
        if (delivery != LinkDelivery.Sent || card?.Email is not { } to)
        {
            logger.LogInformation("Personal link asked for at tenant {TenantId}: {Delivery}", tenant.Id, delivery);
            return;
        }

        var token = await AddAsync(tenant.Id, card.Id, ClientAccessLinkKind.Asked, cancellationToken).ConfigureAwait(false);
        var tokens = MessageTokens.Empty
            .Add("SalonName", tenant.Name)
            .Add("ClientFirstName", card.FirstName)
            .Add(MessageTemplateCatalog.MyBookingsUrlToken, urls.SalonUrl(tenant.Slug, ClientAccessLinkPaths.LinkPath(token, returnPath)));
        var rendered = await templates.RenderAsync(MessageTemplateCatalog.ClientPortalLink, MessageChannel.Email, tenant.Culture, tokens, cancellationToken).ConfigureAwait(false);
        var body = AppointmentNotifier.WithFooter(rendered.Body, tenant.Name, await locations.GetMainAsync(cancellationToken).ConfigureAwait(false));
        await email.SendAsync(new EmailMessage(to, rendered.Subject ?? tenant.Name, await html.ToHtmlAsync(body, tenant, cancellationToken).ConfigureAwait(false), body), cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Personal link emailed to client {ClientId} of tenant {TenantId}: {Delivery}", card.Id, tenant.Id, delivery);
    }

    public async Task<Guid?> OpenAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (!availability.IsOn || !ClientAccessLinkRules.LooksValid(token))
        {
            return null;
        }

        // Found by its hash through the tenant filter: a link of another salon does not exist here.
        var hash = ClientAccessLinkRules.Hash(token!);
        var link = await db.ClientAccessLinks.FirstOrDefaultAsync(l => l.TokenHash == hash, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        if (link is null)
        {
            return null;
        }

        if (!ClientAccessLinkRules.Opens(link, now) || !await CanSignInAsync(link.ClientId, cancellationToken).ConfigureAwait(false))
        {
            logger.LogInformation("Personal link {LinkId} of tenant {TenantId} refused: expired, taken back or its card cannot sign in", link.Id, link.TenantId);
            return null;
        }

        ClientAccessLinkRules.Use(link, now);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Personal link {LinkId} opened for client {ClientId} of tenant {TenantId}", link.Id, link.ClientId, link.TenantId);
        return link.ClientId;
    }

    private async Task<string> AddAsync(Guid tenantId, Guid clientId, ClientAccessLinkKind kind, CancellationToken cancellationToken)
    {
        var token = ClientAccessLinkRules.GenerateToken();
        var link = ClientAccessLinkRules.New(tenantId, clientId, ClientAccessLinkRules.Hash(token), kind, clock.GetCurrentInstant());
        db.ClientAccessLinks.Add(link);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Personal link {LinkId} ({Kind}) made for client {ClientId} of tenant {TenantId}", link.Id, kind, clientId, tenantId);
        return token;
    }

    /// <summary>A card a session of ADR 0083 can hang on: here, with a number, not erased and not merged away.</summary>
    private Task<bool> CanSignInAsync(Guid clientId, CancellationToken cancellationToken)
        => db.Clients.AsNoTracking().AnyAsync(c => c.Id == clientId && c.Phone != null && c.ErasedAt == null && c.MergedIntoClientId == null, cancellationToken);

    private async Task<CardContact?> FindCardAsync(string? emailOrPhone, string currency, CancellationToken cancellationToken)
    {
        if (!LinkRequestContact.TryRead(emailOrPhone, currency, out var address, out var number))
        {
            return null;
        }

        // Email and number are each unique within a salon (ADR 0011), so either finds one card at most.
        var cards = db.Clients.AsNoTracking().Where(c => c.ErasedAt == null && c.MergedIntoClientId == null);
        cards = address is not null ? cards.Where(c => c.Email == address) : cards.Where(c => c.Phone == number);
        return await cards
            .Select(c => new CardContact(c.Id, c.FirstName, c.Email, c.Phone))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<TenantInfo> TenantAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("A client's personal link belongs to a salon, but no tenant is set in the current scope.");
        return await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
    }

    private sealed record CardContact(Guid Id, string FirstName, string? Email, string? Phone)
    {
        /// <summary>Keeps the name, email and phone out of any log line that prints the record.</summary>
        public override string ToString() => $"{nameof(CardContact)} {{ Id = {Id} }}";
    }
}