using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Screens.Code;
using Salon.Tests.Mobile.Fakes;

namespace Salon.Tests.Mobile.Screens;

/// <summary>"Didn't get it? Send again" on the code screen (ADR 0172): it rests until the server's wait is over, and keeps what was typed.</summary>
public class CodeScreenAgainTests
{
    [Fact]
    public async Task It_rests_with_a_countdown_until_the_wait_is_over()
    {
        var (app, screen) = await LoadedAsync();
        (screen.OffersAgain, screen.CanSendAgain).ShouldBe((true, false));
        screen.AgainNote.ShouldBe("You can send it again in 60 s.");
        var told = new List<string?>();
        screen.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        Pass(app, screen, 18.4);
        screen.AgainNote.ShouldBe("You can send it again in 42 s.");
        told.ShouldContain(nameof(screen.AgainNote));
        await screen.SendAgainAsync();
        app.Api.AgainRequests.ShouldBeEmpty("a press while it rests asks for nothing");

        Pass(app, screen, 41.6);
        (screen.CanSendAgain, screen.AgainNote).ShouldBe((true, (string?)null));
        told.ShouldContain(nameof(screen.CanSendAgain));
    }

    [Fact]
    public async Task Sent_says_so_keeps_what_was_typed_and_rests_again()
    {
        var (app, screen) = await LoadedAsync();
        Pass(app, screen, 60);
        screen.Code = "123";

        await screen.SendAgainAsync();

        app.Api.AgainRequests.ShouldBe([Sample.VerificationId]);
        screen.AgainMessage.ShouldBe("We've sent a new code. Any code from the last 10 minutes works.");
        screen.Code.ShouldBe("123");
        (screen.OffersAgain, screen.CanSendAgain).ShouldBe((true, false));
        screen.AgainNote.ShouldBe("You can send it again in 60 s.");
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);

        // Back to the details and forward again: the wait goes on, it does not start over.
        app.Clock.Move(TimeSpan.FromSeconds(20));
        await screen.LoadAsync();
        screen.AgainNote.ShouldBe("You can send it again in 40 s.");
        screen.Code.ShouldBe("123");
    }

    [Fact]
    public async Task The_last_code_of_the_hour_says_so_and_the_button_goes()
    {
        var screen = await PressedAsync(new SendAgainResponse(SendAgainOutcomes.Sent));

        screen.AgainMessage.ShouldBe("We've sent a new code, the last one for now. Any code from the last 10 minutes works.");
        (screen.OffersAgain, screen.CanSendAgain).ShouldBe((false, false));
    }

    [Fact]
    public async Task Too_soon_says_so_and_rests_for_the_servers_wait()
    {
        var screen = await PressedAsync(new SendAgainResponse(SendAgainOutcomes.TooSoon, 25));

        screen.AgainMessage.ShouldBe("It is a little too soon for another code. Please wait, then press Send again.");
        (screen.CanSendAgain, screen.AgainNote).ShouldBe((false, "You can send it again in 25 s."));
    }

    [Fact]
    public async Task The_hours_codes_used_up_says_so_and_a_code_already_sent_can_still_be_typed()
    {
        var screen = await PressedAsync(new SendAgainResponse(SendAgainOutcomes.LimitReached));

        screen.AgainMessage.ShouldBe("We can't send another code for now. Any code from the last 10 minutes works. Or try again in an hour.");
        (screen.OffersAgain, screen.Code, screen.CanVerify).ShouldBe((false, "123456", true));
    }

    [Fact]
    public async Task An_attempt_that_has_ended_goes_back_to_the_time_with_the_time_kept()
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnAgain = _ => ApiResult.Ok(new SendAgainResponse(SendAgainOutcomes.Ended));
        Pass(app, screen, 60);

        await screen.SendAgainAsync();

        await ShouldBeBackAtTimeAsync(app, "This code can't be used any more. Choose your time again and we will send you a new one.");
    }

    [Fact]
    public async Task A_visit_booked_already_goes_to_done()
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnAgain = _ => ApiResult.Ok(new SendAgainResponse(SendAgainOutcomes.Booked, AppointmentId: Sample.AppointmentId));
        Pass(app, screen, 60);

        await screen.SendAgainAsync();

        app.Session.AppointmentId.ShouldBe(Sample.AppointmentId);
        app.Session.VerificationId.ShouldBeNull();
        app.Navigator.Last.ShouldBe(FakeNavigator.Done);
    }

    [Fact]
    public async Task An_attempt_the_server_does_not_know_goes_back_to_the_time()
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnAgain = _ => ApiResult.Refused<SendAgainResponse>(404, new ApiProblem("notFound", string.Empty));
        Pass(app, screen, 60);

        await screen.SendAgainAsync();

        await ShouldBeBackAtTimeAsync(app, "We could not find this booking any more. Please choose your time again.");
    }

    [Fact]
    public async Task No_connection_says_so_keeps_the_code_and_the_button_ready()
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnAgain = _ => ApiResult.Offline<SendAgainResponse>();
        Pass(app, screen, 60);
        screen.Code = "123";

        await screen.SendAgainAsync();

        screen.Message.ShouldBe(app.Text[TextKeys.Offline]);
        (screen.Code, screen.CanSendAgain, screen.AgainMessage).ShouldBe(("123", true, (string?)null));
    }

    [Theory]
    [InlineData(503, "We could not send your code just now.", "We could not send your code just now.")]
    [InlineData(503, "", "Something went wrong. Please try again.")]
    [InlineData(429, "Too many tries from this connection.", "Too many tries from this connection.")]
    public async Task A_refusal_shows_the_servers_sentence_and_the_button_stays_ready(int status, string sentence, string shown)
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnAgain = _ => ApiResult.Refused<SendAgainResponse>(status, new ApiProblem("tooManyCodes", sentence));
        Pass(app, screen, 60);

        await screen.SendAgainAsync();

        (screen.Message, screen.CanSendAgain).ShouldBe((shown, true));
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);
    }

    [Fact]
    public async Task A_double_press_asks_once_and_says_it_is_on_its_way()
    {
        var (app, screen) = await LoadedAsync();
        var gate = new TaskCompletionSource();
        app.Api.AgainGate = gate.Task;
        Pass(app, screen, 60);

        var first = screen.SendAgainAsync();
        (screen.CanSendAgain, screen.AgainNote).ShouldBe((false, "Sending a new code…"));
        await screen.SendAgainAsync();
        gate.SetResult();
        await first;

        app.Api.AgainRequests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_answer_that_comes_after_the_booking_changes_nothing()
    {
        var (app, screen) = await LoadedAsync();
        var gate = new TaskCompletionSource();
        app.Api.AgainGate = gate.Task;
        app.Api.OnAgain = _ => ApiResult.Ok(new SendAgainResponse(SendAgainOutcomes.Ended));
        Pass(app, screen, 60);
        var pressed = screen.SendAgainAsync();
        screen.Code = "123456";
        await screen.VerifyAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Done);

        gate.SetResult();
        await pressed;

        app.Navigator.Last.ShouldBe(FakeNavigator.Done);
        app.Session.AppointmentId.ShouldBe(Sample.AppointmentId);
    }

    [Fact]
    public async Task An_expired_code_stays_on_the_screen_while_another_can_be_asked_for()
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnVerify = (_, _) => ApiResult.Ok(new VerifyResponse(VerifyOutcomes.Expired, null, 0));
        Pass(app, screen, 601);
        screen.Code = "123456";

        await screen.VerifyAsync();

        screen.CodeError.ShouldBe("This code has expired. Press Send again to get a new one.");
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);
        app.Session.VerificationId.ShouldBe(Sample.VerificationId);

        await screen.SendAgainAsync();
        screen.CodeError.ShouldBeNull();
    }

    [Fact]
    public async Task A_server_without_send_again_is_not_asked_for_it()
    {
        var app = new Harness();
        app.Api.OnStart = _ => ApiResult.Ok(new StartBookingResponse(Sample.VerificationId, null, "+44 •••• ••• 789"));
        var (_, screen) = await LoadedAsync(app);

        Pass(app, screen, 60);
        await screen.SendAgainAsync();

        (screen.OffersAgain, screen.CanSendAgain, screen.AgainNote).ShouldBe((false, false, null));
        app.Api.AgainRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_booking_starts_its_own_wait()
    {
        var (app, screen) = await LoadedAsync();
        Pass(app, screen, 60);
        await screen.SendAgainAsync();

        app.Session.CodeSent(Guid.CreateVersion7(), "+44 ••• 111", 30);
        await screen.LoadAsync();

        (screen.AgainMessage, screen.AgainNote).ShouldBe((null, "You can send it again in 30 s."));
    }

    [Fact]
    public async Task A_phone_clock_set_back_never_makes_the_wait_longer()
    {
        var (app, screen) = await LoadedAsync();

        Pass(app, screen, -3600);
        screen.AgainNote.ShouldBe("You can send it again in 60 s.");
        Pass(app, screen, 60);

        screen.CanSendAgain.ShouldBeTrue();
    }

    private static void Pass(Harness app, CodeScreen screen, double seconds)
    {
        app.Clock.Move(TimeSpan.FromSeconds(seconds));
        screen.Tick();
    }

    private static async Task<CodeScreen> PressedAsync(SendAgainResponse answer)
    {
        var (app, screen) = await LoadedAsync();
        app.Api.OnAgain = _ => ApiResult.Ok(answer);
        Pass(app, screen, 60);
        screen.Code = "123456";
        await screen.SendAgainAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);
        return screen;
    }

    private static async Task<(Harness App, CodeScreen Screen)> LoadedAsync(Harness? harness = null)
    {
        var app = harness ?? new Harness();
        if (harness is null)
        {
            app.Api.OnStart = _ => ApiResult.Ok(new StartBookingResponse(Sample.VerificationId, null, "+44 •••• ••• 789", WaitSeconds: 60));
        }

        await app.ReadyForDetailsAsync();
        var details = app.DetailsScreen();
        await details.LoadAsync();
        details.FirstName = "Ada";
        details.LastName = "Lovelace";
        details.Phone = "07700900789";
        await details.SubmitAsync();
        app.Navigator.Last.ShouldBe(FakeNavigator.Code);

        var screen = app.CodeScreen();
        await screen.LoadAsync();
        return (app, screen);
    }

    private static async Task ShouldBeBackAtTimeAsync(Harness app, string message)
    {
        app.Navigator.Last.ShouldBe(FakeNavigator.Time);
        app.Session.VerificationId.ShouldBeNull();
        app.Session.Start.ShouldBe("2026-11-26T09:45:00Z");
        var time = app.TimeScreen();
        await time.LoadAsync();
        time.Message.ShouldBe(message);
    }
}