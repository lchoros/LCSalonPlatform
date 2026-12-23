namespace Salon.Plugin.Sms.Twilio;

/// <summary>
/// The Twilio account the app texts through (ADR 0142), section "Twilio". An API key, not the account's auth token: it
/// can be revoked on its own and cannot manage the account. The secret lives only in the server's own settings, never in
/// the repository. <see cref="From"/> is the sending number in E.164, or an approved alphanumeric sender such as
/// "Bookleo".
/// </summary>
public sealed class TwilioOptions
{
    public const string SectionName = "Twilio";

    /// <summary>"AC…": the account the messages belong to; part of the API address.</summary>
    public string AccountSid { get; set; } = string.Empty;

    /// <summary>"SK…": the API key's id, the user name of the request.</summary>
    public string ApiKeySid { get; set; } = string.Empty;

    /// <summary>The API key's secret, the password of the request. Never logged.</summary>
    public string ApiKeySecret { get; set; } = string.Empty;

    public string From { get; set; } = string.Empty;

    /// <summary>Twilio's API in its default region (US1); another region is another address and its own key.</summary>
    public Uri BaseAddress { get; set; } = new("https://api.twilio.com/");

    internal Uri MessagesUri() => new(BaseAddress, $"2010-04-01/Accounts/{Uri.EscapeDataString(AccountSid)}/Messages.json");

    /// <summary>Names the settings still empty, so a half-configured server says what to fill in before anything is sent.</summary>
    internal void ThrowIfIncomplete()
    {
        var missing = new (string Name, string Value)[]
            {
                (nameof(AccountSid), AccountSid),
                (nameof(ApiKeySid), ApiKeySid),
                (nameof(ApiKeySecret), ApiKeySecret),
                (nameof(From), From),
            }
            .Where(setting => string.IsNullOrWhiteSpace(setting.Value))
            .Select(setting => $"{SectionName}:{setting.Name}")
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Twilio is the text provider but {string.Join(", ", missing)} is not set.");
        }
    }
}