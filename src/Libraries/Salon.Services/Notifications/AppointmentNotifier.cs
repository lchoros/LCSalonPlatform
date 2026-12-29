using Microsoft.Extensions.Logging;
using Salon.Core.Messaging;
using Salon.Core.Settings;
using Salon.Services.ClientPortal;
using Salon.Services.Locations;
using Salon.Services.Messaging;
using Salon.Services.Settings;

namespace Salon.Services.Notifications;

/// <summary>
/// Hands one message about an appointment to one channel (ADR 0025): renders the template in the salon's culture and
/// gives it to the SMS or the email sender. Each caller decides <em>whether</em> a message is due; this only knows
/// <em>how</em> it goes out, so the rules are written once and both channels behave the same. Log lines carry ids,
/// never a phone number or an address.
/// An email ends with where the salon is and its phone number once the salon has entered them (ADR 0027), and its HTML
/// part starts with the salon's logo when it has one (<see cref="IClientEmailHtml"/>, ADR 0132); a text stays as short
/// as its template.
/// A message whose wording uses the tag of the client's personal link (ADR 0113) gets a new link for that client;
/// where there can be none (the feature is off, the card cannot sign in) the tag renders nothing, and in an email the
/// line that holds it is left out. A wording without the tag makes no link.
/// </summary>
public sealed class AppointmentNotifier(
    IMessageTemplateService templates,
    ISettingService settings,
    ILocationService locations,
    IClientAccessLinkService links,
    IClientEmailHtml html,
    ISmsSender sms,
    IEmailSender email,
    ILogger<AppointmentNotifier> logger)
{
    /// <summary>
    /// True when the message was handed to the channel's sender; false when the client cannot be reached on that channel
    /// (no phone, no email) or the salon has switched emails off. A sender that throws is the caller's to handle.
    /// </summary>
    public async Task<bool> SendAsync(MessageChannel channel, string templateKey, AppointmentMessageData data, MessageTokens tokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(templateKey);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(tokens);

        var to = channel == MessageChannel.Email ? data.ClientEmail : data.ClientPhone;
        if (to is null)
        {
            logger.LogInformation("The client of appointment {AppointmentId} cannot be reached by {Channel}; {Template} skipped", data.AppointmentId, ChannelName(channel), templateKey);
            return false;
        }

        if (channel == MessageChannel.Email && !(await settings.LoadAsync<NotificationSettings>(cancellationToken).ConfigureAwait(false)).EmailEnabled)
        {
            logger.LogDebug("Emails are switched off for tenant {TenantId}; {Template} for appointment {AppointmentId} skipped", data.Tenant.Id, templateKey, data.AppointmentId);
            return false;
        }

        var rendered = await RenderAsync(channel, templateKey, data, tokens, cancellationToken).ConfigureAwait(false);
        if (!rendered.IsComplete)
        {
            logger.LogWarning("Template {Template} ({Channel}) of tenant {TenantId} has unresolved tokens: {Tokens}", templateKey, ChannelName(channel), data.Tenant.Id, string.Join(", ", rendered.MissingTokens));
        }

        if (channel == MessageChannel.Email)
        {
            var body = WithFooter(rendered.Body, data.Tenant.Name, await locations.GetMainAsync(cancellationToken).ConfigureAwait(false));
            await email.SendAsync(new EmailMessage(to, rendered.Subject ?? data.Tenant.Name, await html.ToHtmlAsync(body, data.Tenant, cancellationToken).ConfigureAwait(false), body), cancellationToken).ConfigureAwait(false);
            logger.LogInformation("{Template} email for appointment {AppointmentId} handed to the mail sender", templateKey, data.AppointmentId);
        }
        else
        {
            await sms.SendAsync(new SmsMessage(to, rendered.Body), cancellationToken).ConfigureAwait(false);
            logger.LogInformation("{Template} SMS for appointment {AppointmentId} handed to {Provider}", templateKey, data.AppointmentId, sms.SystemName);
        }

        return true;
    }

    /// <summary>The template with the client's personal link put in where the wording asks for it (ADR 0113).</summary>
    private async Task<RenderedTemplate> RenderAsync(MessageChannel channel, string templateKey, AppointmentMessageData data, MessageTokens tokens, CancellationToken cancellationToken)
    {
        const string tag = MessageTemplateCatalog.MyBookingsUrlToken;
        var text = await templates.GetAsync(templateKey, channel, data.Tenant.Culture, cancellationToken).ConfigureAwait(false);
        var subject = text.Subject;
        var body = text.Body;
        if (MessageTemplateCatalog.Get(templateKey).AllowsToken(tag) && (MessageTemplateRenderer.Uses(body, tag) || (subject is not null && MessageTemplateRenderer.Uses(subject, tag))))
        {
            var link = await links.IssueForMessageAsync(data.ClientId, channel, cancellationToken).ConfigureAwait(false);
            tokens = tokens.Add(tag, link ?? string.Empty);
            if (link is null && channel == MessageChannel.Email)
            {
                body = MessageTemplateRenderer.WithoutLinesUsing(body, tag);
            }
        }

        // The salon wrote no note about its decision (ADR 0173): the line for it goes, as the line of a missing link does.
        if (channel == MessageChannel.Email && tokens.TryGet(MessageTemplateCatalog.SalonNoteToken, out var note) && note.Length == 0)
        {
            body = MessageTemplateRenderer.WithoutLinesUsing(body, MessageTemplateCatalog.SalonNoteToken);
        }

        var renderedSubject = subject is null ? null : MessageTemplateRenderer.Render(subject, tokens);
        var renderedBody = MessageTemplateRenderer.Render(body, tokens);
        var missing = (renderedSubject?.MissingTokens ?? []).Concat(renderedBody.MissingTokens).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new RenderedTemplate(renderedSubject?.Text, renderedBody.Text, missing.AsReadOnly());
    }

    /// <summary>
    /// What a log line calls a channel. A fixed word per channel, never the value itself: a log line must not carry
    /// anything that came from a client, and a scanner cannot tell the channel "Email" from an email address.
    /// </summary>
    public static string ChannelName(MessageChannel channel) => channel switch
    {
        MessageChannel.Sms => "SMS",
        MessageChannel.Email => "email",
        _ => "unknown",
    };

    /// <summary>The body followed by a blank line and the salon's name, address and phone number, one per line.</summary>
    public static string WithFooter(string body, string salonName, SalonLocation? location)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(salonName);
        if (location is null)
        {
            return body;
        }

        string?[] lines = [location.Name ?? salonName, location.Address, location.Phone];
        return body.TrimEnd() + "\n\n" + string.Join('\n', lines.Where(l => !string.IsNullOrWhiteSpace(l)));
    }
}