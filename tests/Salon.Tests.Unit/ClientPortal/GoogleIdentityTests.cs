using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NodaTime;
using NSubstitute;
using Salon.Services.Notifications;
using Salon.Web.Framework.ClientPortal;

namespace Salon.Tests.Unit.ClientPortal;

/// <summary>
/// What is asked of Google and what is believed of its answer (ADR 0163): a token counts only when Google made it, for
/// this app, for this very attempt and just now; and an address counts as proven only when Google answers for it.
/// </summary>
public class GoogleIdentityTests
{
    private const string ClientId = "123.apps.googleusercontent.com";
    private const string Secret = "GOCSPX-secret";
    private const string Nonce = "nonce-of-this-attempt";
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 28, 12, 0);

    [Fact]
    public void The_client_is_asked_to_pick_an_account_and_nothing_but_name_and_address_is_requested()
    {
        var url = Identity(new FakeGoogleServer()).AuthorizeUrl(new GoogleSignInRequest("sealed+state/=", Nonce, "challenge"));

        url.GetLeftPart(UriPartial.Path).ShouldBe("https://accounts.google.com/o/oauth2/v2/auth");
        var query = QueryHelpers.ParseQuery(url.Query).ToDictionary(p => p.Key, p => p.Value.ToString());
        query.ShouldBe(
            new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["redirect_uri"] = "https://app.salon.example/signin/google",
                ["response_type"] = "code",
                ["scope"] = "openid email profile",
                ["prompt"] = "select_account",
                ["state"] = "sealed+state/=",
                ["nonce"] = Nonce,
                ["code_challenge"] = "challenge",
                ["code_challenge_method"] = "S256",
            },
            ignoreOrder: true);
    }

    [Fact]
    public async Task The_code_is_exchanged_with_the_secret_and_the_verifier_at_the_registered_address()
    {
        var google = new FakeGoogleServer { Reply = Token() };

        var account = await Identity(google, new Uri("https://login.salon.example/google")).ExchangeAsync("the-code", "the-verifier", Nonce);

        account.ShouldBe(new GoogleAccount("olivia@gmail.com", true, "Olivia", "Brown"));
        google.Uri.ShouldBe(new Uri("https://oauth2.googleapis.com/token"), "the secret and the code are in the body, never in the address");
        google.Form.ShouldBe(
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = "the-code",
                ["code_verifier"] = "the-verifier",
                ["client_id"] = ClientId,
                ["client_secret"] = Secret,
                ["redirect_uri"] = "https://login.salon.example/google",
            },
            ignoreOrder: true);
        account!.ToString().ShouldNotContain("olivia", Case.Insensitive);
    }

    [Theory]
    [InlineData("iss", "https://accounts.evil.example")]
    [InlineData("aud", "somebody-else.apps.googleusercontent.com")]
    [InlineData("nonce", "nonce-of-another-attempt")]
    [InlineData("email", "not an address")]
    [InlineData("iss", null)]
    [InlineData("aud", null)]
    [InlineData("nonce", null)]
    [InlineData("email", null)]
    [InlineData("exp", null)]
    public async Task A_token_that_is_not_googles_not_ours_or_not_for_this_attempt_is_refused(string claim, string? value)
        => (await ReadAsync(claims => claims[claim] = value)).ShouldBeNull();

    [Fact]
    public async Task A_token_past_its_time_is_refused_with_a_minute_for_clocks_that_disagree()
    {
        (await ReadAsync(claims => claims["exp"] = (Now - Duration.FromMinutes(2)).ToUnixTimeSeconds())).ShouldBeNull();
        (await ReadAsync(claims => claims["exp"] = (Now - Duration.FromSeconds(30)).ToUnixTimeSeconds())).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("Olivia@Gmail.com", true, null, true)]
    [InlineData("olivia@gmail.com", false, null, false)]
    [InlineData("olivia@salon.example", true, "salon.example", true)]
    [InlineData("olivia@salon.example", false, "salon.example", false)]
    [InlineData("olivia@salon.example", true, null, false)]
    [InlineData("olivia@salon.example", true, "", false)]
    [InlineData("olivia@notgmail.com", true, null, false)]
    [InlineData("olivia@gmail.com.evil.example", true, null, false)]
    public async Task An_address_is_proven_only_where_google_runs_the_mailbox(string email, bool verified, string? domain, bool proven)
    {
        var account = await ReadAsync(claims =>
        {
            claims["email"] = email;
            claims["email_verified"] = verified;
            claims["hd"] = domain;
        });

        account.ShouldNotBeNull().IsProven.ShouldBe(proven);
        account.Email.ShouldBe(email.ToLowerInvariant());
    }

    [Fact]
    public async Task A_missing_name_is_no_problem()
    {
        var account = await ReadAsync(claims =>
        {
            claims["given_name"] = null;
            claims["family_name"] = 7;
        });

        account.ShouldBe(new GoogleAccount("olivia@gmail.com", true));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(HttpStatusCode.OK, "[]")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"id_token\":5}")]
    [InlineData(HttpStatusCode.OK, "{\"id_token\":\"no-dots\"}")]
    [InlineData(HttpStatusCode.OK, "{\"id_token\":\"a.!!!.c\"}")]
    [InlineData(HttpStatusCode.OK, "{\"id_token\":\"a.W10.c\"}")]
    public async Task A_refusal_or_nonsense_is_an_answer_and_not_an_error(HttpStatusCode status, string reply)
        => (await Identity(new FakeGoogleServer { Status = status, Reply = reply }).ExchangeAsync("code", "verifier", Nonce)).ShouldBeNull();

    [Fact]
    public async Task Google_out_of_reach_or_too_slow_is_an_answer_too_but_a_client_who_left_is_not_kept_waiting()
    {
        (await Identity(new FakeGoogleServer { Failure = new HttpRequestException("no route") }).ExchangeAsync("code", "verifier", Nonce)).ShouldBeNull();
        (await Identity(new FakeGoogleServer { Failure = new TaskCanceledException("timeout") }).ExchangeAsync("code", "verifier", Nonce)).ShouldBeNull();

        using var left = new CancellationTokenSource();
        await left.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => Identity(new FakeGoogleServer { Reply = Token() }).ExchangeAsync("code", "verifier", Nonce, left.Token));
    }

    private static Task<GoogleAccount?> ReadAsync(Action<Dictionary<string, object?>> change)
        => Identity(new FakeGoogleServer { Reply = Token(change) }).ExchangeAsync("code", "verifier", Nonce);

    private static string Token(Action<Dictionary<string, object?>>? change = null)
    {
        var claims = new Dictionary<string, object?>
        {
            ["iss"] = "https://accounts.google.com",
            ["aud"] = ClientId,
            ["exp"] = (Now + Duration.FromHours(1)).ToUnixTimeSeconds(),
            ["nonce"] = Nonce,
            ["email"] = "olivia@gmail.com",
            ["email_verified"] = true,
            ["given_name"] = "Olivia",
            ["family_name"] = "Brown",
        };
        change?.Invoke(claims);
        var present = claims.Where(c => c.Value is not null).ToDictionary(c => c.Key, c => c.Value);
        return JsonSerializer.Serialize(new { access_token = "unused", id_token = $"header.{WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(present))}.signature" });
    }

    private static GoogleIdentity Identity(FakeGoogleServer google, Uri? callback = null)
    {
        var options = Substitute.For<IOptionsMonitor<GoogleOptions>>();
        options.CurrentValue.Returns(new GoogleOptions { ClientId = ClientId, ClientSecret = Secret, CallbackUrl = callback });
        var clock = Substitute.For<IClock>();
        clock.GetCurrentInstant().Returns(Now);
        var urls = Substitute.For<IPublicUrlBuilder>();
        urls.PlatformUrl(ClientPortalDefaults.GoogleCallbackPath).Returns("https://app.salon.example/signin/google");
        return new GoogleIdentity(new HttpClient(google), options, urls, clock, NullLogger<GoogleIdentity>.Instance);
    }

    /// <summary>Stands in for oauth2.googleapis.com and keeps what it was sent.</summary>
    private sealed class FakeGoogleServer : HttpMessageHandler
    {
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        public string Reply { get; init; } = "{}";

        public Exception? Failure { get; init; }

        public Uri? Uri { get; private set; }

        public Dictionary<string, string> Form { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is not null)
            {
                throw Failure;
            }

            Uri = request.RequestUri;
            Form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken)).ToDictionary(p => p.Key, p => p.Value.ToString());
            return new HttpResponseMessage(Status) { Content = new StringContent(Reply, Encoding.UTF8, "application/json") };
        }
    }
}