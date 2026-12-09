using System.Net;
using System.Text;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Screens.Details;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>
/// Send code when the code could not be sent (ADR 0122): the server answers 503 with <c>Retry-After</c> and its own
/// sentence when the text provider fails, and anything in front of it may answer a bare 503 or 500. Driven through the
/// real <see cref="BookingApiClient"/> over a fake host, so the whole way from the HTTP answer to the screen is tested.
/// Whatever the answer, the form keeps everything typed, says what happened, and Send code can be pressed again.
/// </summary>
public class CodeNotSentTests
{
    private const string ServersSentence = "We could not send your code just now. Please try again in a moment.";

    private const string TermsJson = """
        {"requiresSmsCode":true,"consentWording":"Yes please.","privacyUrl":"/privacy","freeChangeHours":24,
         "lateCancellationFeePercent":50,"noShowFeePercent":100}
        """;

    private const string CodeSentJson = """{"verificationId":"0190c000-0000-7000-8000-000000000001","appointmentId":null,"maskedPhone":"+44 •••• ••• 789"}""";

    [Fact]
    public async Task A_503_with_the_servers_sentence_shows_that_sentence_keeps_the_form_and_lets_send_code_be_pressed_again()
    {
        var host = new FakeHost();
        host.StartAnswer = () => Answer(HttpStatusCode.ServiceUnavailable, $$"""{"code":"tooManyCodes","message":"{{ServersSentence}}","fields":null}""", retryAfter: 30);
        var (app, screen) = await LoadedAsync(host);
        Fill(screen);

        await screen.SubmitAsync();

        screen.Message.ShouldBe(ServersSentence);
        ShouldKeepTheFormAndAllowAnotherTry(app, screen);
        await ShouldSendTheCodeOnTheNextPressAsync(app, screen, host);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "<html><body>Service Unavailable</body></html>")]
    [InlineData(HttpStatusCode.InternalServerError, """{"type":"https://tools.ietf.org/html/rfc9110#section-15.6.1","title":"An error occurred.","status":500}""")]
    public async Task A_failure_without_a_sentence_of_ours_says_try_again_in_the_apps_words(HttpStatusCode status, string body)
    {
        var host = new FakeHost();
        host.StartAnswer = () => Answer(status, body, mediaType: body.StartsWith('<') ? "text/html" : "application/json");
        var (app, screen) = await LoadedAsync(host);
        Fill(screen);

        await screen.SubmitAsync();

        screen.Message.ShouldBe(app.Text[TextKeys.Unexpected]);
        screen.Message.ShouldBe("Something went wrong. Please try again.");
        ShouldKeepTheFormAndAllowAnotherTry(app, screen);
        await ShouldSendTheCodeOnTheNextPressAsync(app, screen, host);
    }

    [Fact]
    public async Task A_503_named_too_many_codes_without_a_sentence_says_try_again_not_wait_an_hour()
    {
        // "tooManyCodes" on a 503 is the provider failing, not this number's limit: the app's 429 words ("Please wait an
        // hour") would send the client away for nothing.
        var host = new FakeHost();
        host.StartAnswer = () => Answer(HttpStatusCode.ServiceUnavailable, """{"code":"tooManyCodes","message":"","fields":null}""", retryAfter: 30);
        var (app, screen) = await LoadedAsync(host);
        Fill(screen);

        await screen.SubmitAsync();

        screen.Message.ShouldBe(app.Text[TextKeys.Unexpected]);
        ShouldKeepTheFormAndAllowAnotherTry(app, screen);
        await ShouldSendTheCodeOnTheNextPressAsync(app, screen, host);
    }

    [Fact]
    public async Task A_429_without_a_sentence_still_says_to_wait()
    {
        var host = new FakeHost();
        host.StartAnswer = () => Answer(HttpStatusCode.TooManyRequests, string.Empty);
        var (app, screen) = await LoadedAsync(host);
        Fill(screen);

        await screen.SubmitAsync();

        screen.Message.ShouldBe(app.Text[TextKeys.DetailsTooManyCodes]);
        ShouldKeepTheFormAndAllowAnotherTry(app, screen);
    }

    private static void ShouldKeepTheFormAndAllowAnotherTry(Harness app, DetailsScreen screen)
    {
        (screen.FirstName, screen.LastName, screen.Phone, screen.Email, screen.MarketingConsent).ShouldBe((" Ada ", "Lovelace", "07700 900789 ", "ada@example.com", true));
        (screen.FirstNameError, screen.LastNameError, screen.PhoneError, screen.EmailError).ShouldBe((null, null, null, null));
        screen.IsBusy.ShouldBeFalse();
        screen.HasError.ShouldBeFalse("the form stays; only the message over it says what happened");
        screen.SubmitCommand.CanExecute(null).ShouldBeTrue();
        app.Navigator.Last.ShouldBe(FakeNavigator.Details);
        app.Session.VerificationId.ShouldBeNull();
        app.Session.Availability.ShouldNotBeNull().ChosenStart.ShouldNotBeNull("the chosen time is kept");
    }

    private static async Task ShouldSendTheCodeOnTheNextPressAsync(Harness app, DetailsScreen screen, FakeHost host)
    {
        host.StartAnswer = () => Answer(HttpStatusCode.OK, CodeSentJson);

        await screen.SubmitAsync();

        host.StartBodies.Count.ShouldBe(2);
        host.StartBodies[1].ShouldBe(host.StartBodies[0], "the same visit and details are sent again");
        app.Session.VerificationId.ShouldBe(Sample.VerificationId);
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);
    }

    private static async Task<(Harness App, DetailsScreen Screen)> LoadedAsync(FakeHost host)
    {
        var app = new Harness();
        await app.ReadyForDetailsAsync();
        var client = new BookingApiClient(new HttpClient(host), new SalonAppOptions { BaseAddress = Harness.Host });
        var screen = new DetailsScreen(client, app.Navigator, app.Session, app.Text);
        await screen.LoadAsync();
        screen.HasError.ShouldBeFalse();
        return (app, screen);
    }

    private static void Fill(DetailsScreen screen)
    {
        screen.FirstName = " Ada ";
        screen.LastName = "Lovelace";
        screen.Phone = "07700 900789 ";
        screen.Email = "ada@example.com";
        screen.MarketingConsent = true;
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string body, int? retryAfter = null, string mediaType = "application/json")
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
        if (retryAfter is { } seconds)
        {
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        }

        return response;
    }

    /// <summary>The salon's host as far as the details screen needs it: the terms, and whatever a test makes start answer.</summary>
    private sealed class FakeHost : HttpMessageHandler
    {
        public Func<HttpResponseMessage> StartAnswer { get; set; } = () => Answer(HttpStatusCode.OK, CodeSentJson);

        public List<string> StartBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == BookingApi.Terms)
            {
                return Answer(HttpStatusCode.OK, TermsJson);
            }

            if (path == BookingApi.Start)
            {
                StartBodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
                return StartAnswer();
            }

            return Answer(HttpStatusCode.NotFound, string.Empty);
        }
    }

}