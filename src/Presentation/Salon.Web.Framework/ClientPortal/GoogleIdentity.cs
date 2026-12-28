using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;
using Salon.Services.Clients;
using Salon.Services.Notifications;

namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// Google's OpenID Connect over the framework's own HTTP client (ADR 0163): no package. The token is read from Google's
/// answer to our own request, over TLS, so its signature is not checked again (OpenID Connect Core 3.1.3.7, point 6);
/// a token that arrives any other way must never be read here. Log lines carry a status and Google's error word only.
/// </summary>
internal sealed class GoogleIdentity(HttpClient http, IOptionsMonitor<GoogleOptions> options, IPublicUrlBuilder urls, IClock clock, ILogger<GoogleIdentity> logger) : IGoogleIdentity
{
    private const string AuthorizeAddress = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string GmailSuffix = "@gmail.com";
    private const int ErrorMaxLength = 40;

    private static readonly Uri TokenAddress = new("https://oauth2.googleapis.com/token");
    private static readonly string[] Issuers = ["https://accounts.google.com", "accounts.google.com"];
    private static readonly Duration ClockSkew = Duration.FromMinutes(1);

    /// <summary>The client waits on the page for this, and Google's answer is a few kilobytes.</summary>
    public static void Configure(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.Timeout = TimeSpan.FromSeconds(10);
        client.MaxResponseContentBufferSize = 64 * 1024;
    }

    public Uri AuthorizeUrl(GoogleSignInRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.CurrentValue;
        return new Uri(QueryHelpers.AddQueryString(AuthorizeAddress, new Dictionary<string, string?>
        {
            ["client_id"] = settings.ClientId.Trim(),
            ["redirect_uri"] = CallbackUrl(settings),
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["prompt"] = "select_account",
            ["state"] = request.State,
            ["nonce"] = request.Nonce,
            ["code_challenge"] = request.CodeChallenge,
            ["code_challenge_method"] = "S256",
        }));
    }

    public async Task<GoogleAccount?> ExchangeAsync(string code, string codeVerifier, string nonce, CancellationToken cancellationToken = default)
    {
        var settings = options.CurrentValue;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
            ["client_id"] = settings.ClientId.Trim(),
            ["client_secret"] = settings.ClientSecret.Trim(),
            ["redirect_uri"] = CallbackUrl(settings),
        });
        try
        {
            using var response = await http.PostAsync(TokenAddress, form, cancellationToken).ConfigureAwait(false);
            var reply = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Google refused a sign-in code: HTTP {Status}, {Error}", (int)response.StatusCode, ErrorWord(reply));
                return null;
            }

            var account = ReadAccount(reply, settings.ClientId.Trim(), nonce);
            if (account is null)
            {
                logger.LogWarning("Google's answer to a sign-in code could not be used");
            }

            return account;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning("Google could not be reached to sign a client in: {Reason}", ex.GetType().Name);
            return null;
        }
    }

    private string CallbackUrl(GoogleOptions settings)
        => settings.CallbackUrl?.AbsoluteUri ?? urls.PlatformUrl(ClientPortalDefaults.GoogleCallbackPath);

    /// <summary>The person in the token, or null when it is not Google's, not for us, not for this attempt or not of now.</summary>
    private GoogleAccount? ReadAccount(string reply, string clientId, string nonce)
    {
        if (Parse(reply) is not { } answer || Text(answer, "id_token")?.Split('.') is not [_, var body, _] || Decode(body) is not { } claims)
        {
            return null;
        }

        var meantForUs = Issuers.Contains(Text(claims, "iss"), StringComparer.Ordinal)
            && Text(claims, "aud") == clientId
            && Text(claims, "nonce") == nonce
            && claims.TryGetProperty("exp", out var exp) && exp.ValueKind == JsonValueKind.Number && exp.TryGetInt64(out var seconds)
            && clock.GetCurrentInstant().ToUnixTimeSeconds() < seconds + (long)ClockSkew.TotalSeconds;
        if (!meantForUs || !EmailAddress.TryNormalise(Text(claims, "email"), out var email) || email is null)
        {
            return null;
        }

        var verified = claims.TryGetProperty("email_verified", out var said) && said.ValueKind == JsonValueKind.True;
        var googlesOwn = email.EndsWith(GmailSuffix, StringComparison.Ordinal) || !string.IsNullOrWhiteSpace(Text(claims, "hd"));
        return new GoogleAccount(email, verified && googlesOwn, Text(claims, "given_name"), Text(claims, "family_name"));
    }

    private static JsonElement? Decode(string segment)
    {
        try
        {
            return Parse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(segment)));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>A JSON object; null for anything else.</summary>
    private static JsonElement? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement json, string name)
        => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>"invalid_client" and the like, which says what to put right on the server; nothing longer or stranger.</summary>
    private static string ErrorWord(string reply)
        => Parse(reply) is { } answer && Text(answer, "error") is { Length: > 0 and <= ErrorMaxLength } word && word.All(c => char.IsAsciiLetterLower(c) || c == '_')
            ? word
            : "no reason given";
}