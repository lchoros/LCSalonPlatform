using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Salon.Core.Messaging;
using Salon.Plugin.Sms.Twilio;

namespace Salon.Tests.Unit.Plugins;

/// <summary>
/// Texts through Twilio (ADR 0142): one form POST to its Messages API, signed with an API key. No test reaches Twilio;
/// a handler stands in for it and keeps what was sent.
/// </summary>
public class TwilioSmsSenderTests
{
    private const string AccountSid = "AC00000000000000000000000000000001";
    private const string ApiKeySid = "SK00000000000000000000000000000002";
    private const string ApiKeySecret = "not-a-real-secret";

    [Fact]
    public async Task Sends_the_text_to_twilio_s_messages_api_signed_with_the_api_key()
    {
        var twilio = new FakeTwilio(HttpStatusCode.Created, """{"sid":"SM00000000000000000000000000000003","status":"queued"}""");
        var sender = Sender(twilio, Settings());

        await sender.SendAsync(new SmsMessage("+447700900123", "Your Studio 20 code is 123456 & it lasts 10 min"));

        twilio.Method.ShouldBe(HttpMethod.Post);
        twilio.Uri.ShouldBe(new Uri($"https://api.twilio.com/2010-04-01/Accounts/{AccountSid}/Messages.json"));
        twilio.Authorization.ShouldBe("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ApiKeySid}:{ApiKeySecret}")));
        twilio.Form.ShouldBe(new Dictionary<string, string>
        {
            ["To"] = "+447700900123",
            ["From"] = "+447700900000",
            ["Body"] = "Your Studio 20 code is 123456 & it lasts 10 min",
        });
        sender.SystemName.ShouldBe("Sms.Twilio");
    }

    [Fact]
    public async Task A_refusal_names_twilio_s_code_and_never_the_number_or_the_key()
    {
        // A trial account may text only its verified numbers; Twilio's own message names the number it refused.
        var twilio = new FakeTwilio(
            HttpStatusCode.BadRequest,
            """{"code":21608,"message":"The number +447700900123 is unverified. Trial accounts cannot send messages to unverified numbers.","more_info":"https://www.twilio.com/docs/errors/21608","status":400}""");

        var refused = await Should.ThrowAsync<TwilioSendException>(() => Sender(twilio, Settings()).SendAsync(new SmsMessage("+447700900123", "Your code is 123456")));

        refused.Status.ShouldBe(400);
        refused.Code.ShouldBe(21608);
        refused.Message.ShouldContain("21608");
        refused.Message.ShouldNotContain("+447700900123");
        refused.Message.ShouldNotContain("123456");
        refused.Message.ShouldNotContain(ApiKeySecret);
    }

    [Fact]
    public async Task An_answer_that_is_not_twilio_s_still_fails_plainly()
    {
        // A proxy's or a load balancer's page instead of Twilio's JSON.
        var twilio = new FakeTwilio(HttpStatusCode.BadGateway, "<html>Bad gateway</html>");

        var refused = await Should.ThrowAsync<TwilioSendException>(() => Sender(twilio, Settings()).SendAsync(new SmsMessage("+447700900123", "Hello")));

        refused.Status.ShouldBe(502);
        refused.Code.ShouldBeNull();
    }

    [Fact]
    public async Task Without_its_key_it_sends_nothing_and_names_the_missing_settings()
    {
        var twilio = new FakeTwilio(HttpStatusCode.Created, "{}");
        var settings = Settings();
        settings.ApiKeySecret = string.Empty;
        settings.From = " ";

        var missing = await Should.ThrowAsync<InvalidOperationException>(() => Sender(twilio, settings).SendAsync(new SmsMessage("+447700900123", "Hello")));

        missing.Message.ShouldContain("Twilio:ApiKeySecret");
        missing.Message.ShouldContain("Twilio:From");
        missing.Message.ShouldNotContain("Twilio:AccountSid");
        twilio.Uri.ShouldBeNull("nothing was sent");
    }

    private static TwilioOptions Settings() => new()
    {
        AccountSid = AccountSid,
        ApiKeySid = ApiKeySid,
        ApiKeySecret = ApiKeySecret,
        From = "+447700900000",
    };

    private static TwilioSmsSender Sender(FakeTwilio twilio, TwilioOptions settings)
        => new(new TwilioHttp(twilio), new FixedOptions(settings), NullLogger<TwilioSmsSender>.Instance);

    private sealed class FixedOptions(TwilioOptions value) : IOptionsMonitor<TwilioOptions>
    {
        public TwilioOptions CurrentValue => value;

        public TwilioOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<TwilioOptions, string?> listener) => null;
    }

    /// <summary>Stands in for api.twilio.com: answers once with the given reply and keeps the request.</summary>
    private sealed class FakeTwilio(HttpStatusCode status, string reply) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public Uri? Uri { get; private set; }

        public string? Authorization { get; private set; }

        public Dictionary<string, string> Form { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                Form[Decode(parts[0])] = Decode(parts.Length > 1 ? parts[1] : string.Empty);
            }

            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }

        private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
    }
}
