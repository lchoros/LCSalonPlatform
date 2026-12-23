using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Salon.Core.Messaging;

namespace Salon.Plugin.Sms.Twilio;

/// <summary>
/// Sends a text through Twilio's Messages API (ADR 0142): one form POST, signed with an API key. Twilio queues the text
/// and answers at once, so the client waiting for a code is not held while it travels. A refusal becomes
/// <see cref="TwilioSendException"/>; the caller decides what the client is told (ADR 0120). The log names Twilio's id
/// for the message, or its error code, and never the number, the text or the key.
/// </summary>
public sealed class TwilioSmsSender(TwilioHttp http, IOptionsMonitor<TwilioOptions> options, ILogger<TwilioSmsSender> logger) : ISmsSender
{
    public const string PluginSystemName = "Sms.Twilio";

    public string SystemName => PluginSystemName;

    public string DisplayNameKey => "Plugins.Sms.Twilio.DisplayName";

    public async Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var settings = options.CurrentValue;
        settings.ThrowIfIncomplete();

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.MessagesUri());
        request.Content = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("To", message.ToE164),
            new KeyValuePair<string, string>("From", settings.From.Trim()),
            new KeyValuePair<string, string>("Body", message.Body),
        ]);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.ApiKeySid}:{settings.ApiKeySecret}")));

        using var response = await http.Client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var reply = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var code = Read(reply, "code") is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out var value) ? value : (int?)null;
            logger.LogWarning("Twilio refused a text: HTTP {Status}, Twilio error {Code}", (int)response.StatusCode, code);
            throw new TwilioSendException((int)response.StatusCode, code);
        }

        logger.LogInformation("Text handed to Twilio as {MessageSid}", Read(reply, "sid")?.GetString());
    }

    /// <summary>One top-level property of Twilio's JSON answer; null when the answer is not JSON or has no such property.</summary>
    private static JsonElement? Read(string json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(property, out var value)
                ? value.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}