using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Demo;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Screens.Code;
using Salon.Mobile.Core.Screens.Details;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>A code goes by email or by text (ADR 0149), a confirmation too (ADR 0150): the app says only what the server told it.</summary>
public class CodeChannelTests
{
    private const string Phone = "+44 •••• ••• 789";
    private const string Email = "a•••@example.com";

    [Theory]
    [InlineData("en-GB", "email", null, Email, "Enter the code we emailed you", "We've emailed a 6-digit code to a•••@example.com. It is valid for 10 minutes. If it has not arrived, look in your spam folder.")]
    [InlineData("pl-PL", "email", null, Email, "Wpisz kod z e-maila", "Wysłaliśmy 6-cyfrowy kod e-mailem na adres a•••@example.com. Kod jest ważny 10 minut. Jeśli nie dotarł, zajrzyj do folderu spam.")]
    [InlineData("en-GB", "sms", Phone, null, "Enter the code we texted you", "We've texted a 6-digit code to +44\u00A0••••\u00A0•••\u00A0789. It is valid for 10 minutes.")]
    [InlineData("pl-PL", "sms", Phone, null, "Wpisz kod z SMS-a", "Wysłaliśmy 6-cyfrowy kod SMS-em na numer +44\u00A0••••\u00A0•••\u00A0789. Kod jest ważny 10 minut.")]
    [InlineData("en-GB", null, Phone, null, "Enter the code we texted you", "We've texted a 6-digit code to +44\u00A0••••\u00A0•••\u00A0789. It is valid for 10 minutes.")]
    [InlineData("en-GB", null, null, null, "Enter your code", "We've sent you a 6-digit code. It is valid for 10 minutes.")]
    [InlineData("pl-PL", null, null, null, "Wpisz kod", "Wysłaliśmy Ci 6-cyfrowy kod. Kod jest ważny 10 minut.")]
    [InlineData("en-GB", "email", null, null, "Enter your code", "We've sent you a 6-digit code. It is valid for 10 minutes.")]
    [InlineData("en-GB", "somethingNew", Phone, Email, "Enter your code", "We've sent you a 6-digit code. It is valid for 10 minutes.")]
    public async Task The_code_screen_says_how_the_code_went(string culture, string? sentBy, string? phone, string? email, string title, string lead)
    {
        var (_, screen) = await CodeAsync(culture, new StartBookingResponse(Sample.VerificationId, null, phone, sentBy, email));

        screen.Title.ShouldBe(title);
        screen.SentText.ShouldBe(lead);
    }

    [Theory]
    [InlineData(VerifyOutcomes.Expired, "This code has expired. Choose your time again and we will send you a new one.")]
    [InlineData(VerifyOutcomes.TooManyAttempts, "Too many wrong codes. Choose your time again and we will send you a new one.")]
    public async Task Back_at_the_times_nothing_is_said_of_a_text(string outcome, string message)
    {
        var (app, screen) = await CodeAsync("en-GB", new StartBookingResponse(Sample.VerificationId, null, null, "email", Email));
        app.Api.OnVerify = (_, _) => ApiResult.Ok(new VerifyResponse(outcome, null, 0));
        screen.Code = "123456";

        await screen.VerifyAsync();

        app.Session.TakeNotice().ShouldBe(message);
    }

    [Theory]
    [InlineData("en-GB", "Email", "We'll email a 6-digit code to this address to confirm your booking.", "Send code")]
    [InlineData("pl-PL", "E-mail", "Na ten adres wyślemy 6-cyfrowy kod, którym potwierdzisz rezerwację.", "Wyślij kod")]
    public async Task Details_with_an_emailed_code_ask_for_the_address_and_say_why(string culture, string label, string hint, string button)
    {
        var (_, screen) = await DetailsAsync(culture, false, "email");

        (screen.EmailLabel, screen.EmailHint, screen.PhoneHint, screen.SubmitText).ShouldBe((label, hint, null, button));
    }

    [Theory]
    [InlineData("en-GB", "sms", "Email (optional)", "We'll text a 6-digit code to this number to confirm your booking.")]
    [InlineData("pl-PL", "sms", "E-mail (opcjonalnie)", "Wyślemy na ten numer 6-cyfrowy kod, aby potwierdzić rezerwację.")]
    [InlineData("en-GB", null, "Email (optional)", "We'll text a 6-digit code to this number to confirm your booking.")]
    public async Task Details_with_a_texted_code_say_so_under_the_number(string culture, string? sentBy, string label, string hint)
    {
        var (app, screen) = await DetailsAsync(culture, true, sentBy);

        (screen.EmailLabel, screen.EmailHint, screen.PhoneHint, screen.SubmitText).ShouldBe((label, null, hint, app.Text[TextKeys.DetailsSendCode]));
    }

    [Fact]
    public async Task Details_without_a_code_promise_none()
    {
        var (_, screen) = await DetailsAsync("en-GB", false, null);

        (screen.EmailLabel, screen.EmailHint, screen.PhoneHint, screen.SubmitText).ShouldBe(("Email (optional)", null, null, "Book"));
    }

    [Fact]
    public async Task An_address_the_code_needs_is_asked_for_before_anything_is_sent()
    {
        var (app, screen) = await DetailsAsync("en-GB", false, "email");
        (screen.FirstName, screen.LastName, screen.Phone) = ("Ada", "Lovelace", "07700900789");

        await screen.SubmitAsync();

        screen.EmailError.ShouldBe("Enter your email address: we email you a code to confirm the booking.");
        app.Api.StartRequests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("en-GB", "We're sending you a confirmation. See you soon.")]
    [InlineData("pl-PL", "Wysyłamy Ci potwierdzenie. Do zobaczenia.")]
    public void The_confirmation_is_true_by_email_and_by_text(string culture, string words)
    {
        new AppText(culture)[TextKeys.DoneLead].ShouldBe(words);
    }

    [Fact]
    public async Task The_demo_can_email_its_codes()
    {
        var demo = new DemoBookingApi(new MovingClock(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero)), codesByEmail: true);
        (await demo.GetTermsAsync()).Value!.CodeSentBy.ShouldBe("email");
        IReadOnlyList<VisitPartRequest> parts = [new(DemoBookingApi.Brows.Id, BookingApi.AnyStaff)];
        var start = (await demo.GetAvailabilityAsync(new AvailabilityRequest(parts))).Value!.Times[^1].Start;
        var request = new StartBookingRequest(parts, start, "Jane", "Smith", "07700900123", null, false);

        (await demo.StartAsync(request)).Problem!.Fields!.Keys.ShouldBe(["Email"]);
        var sent = (await demo.StartAsync(request with { Email = "jane.smith@example.com" })).Value!;

        (sent.CodeSentBy, sent.MaskedEmail, sent.MaskedPhone).ShouldBe(("email", "j•••@example.com", null));
    }

    private static async Task<(Harness App, DetailsScreen Screen)> DetailsAsync(string culture, bool sms, string? sentBy)
    {
        var app = new Harness();
        app.Server.Terms = app.Server.Terms with { RequiresSmsCode = sms, CodeSentBy = sentBy };
        await app.ReadyForDetailsAsync();
        app.Text.UseCulture(culture);
        var screen = app.DetailsScreen();
        await screen.LoadAsync();
        return (app, screen);
    }

    private static async Task<(Harness App, CodeScreen Screen)> CodeAsync(string culture, StartBookingResponse answer)
    {
        var (app, details) = await DetailsAsync(culture, false, answer.CodeSentBy);
        app.Api.OnStart = _ => ApiResult.Ok(answer);
        (details.FirstName, details.LastName, details.Phone, details.Email) = ("Ada", "Lovelace", "07700900789", "ada@example.com");
        await details.SubmitAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);
        var screen = app.CodeScreen();
        await screen.LoadAsync();
        return (app, screen);
    }
}