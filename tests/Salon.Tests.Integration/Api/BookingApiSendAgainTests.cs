using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Salon.Api.Contracts.Booking;
using Salon.Core.Booking;
using Salon.Core.Messaging;
using Salon.Data;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Api;

/// <summary>
/// <c>POST /api/v1/booking/verify/{id}/again</c> (ADR 0172): "Send again" of the code pages for the app, by the same rule
/// (ADR 0166): a minute's wait, three codes an hour, and the limit on requests for a code from one network address.
/// </summary>
public sealed partial class BookingApiTests
{
    private static readonly Duration AMinute = Duration.FromSeconds(61);

    [Fact]
    public async Task Start_says_how_long_until_another_code_may_be_asked_for()
    {
        using var client = Api();
        var response = await client.PostAsJsonAsync(new Uri(BookingApi.Start, UriKind.Relative), Details([new VisitPartRequest(_cutId, _annaId.ToString())], Instant(10, 0)));

        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        // An app built before ADR 0172 reads the first five as before and skips the last.
        document.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["verificationId", "appointmentId", "maskedPhone", "codeSentBy", "maskedEmail", "waitSeconds"]);
        document.RootElement.GetProperty("waitSeconds").GetInt32().ShouldBeInRange(50, 60);
    }

    [Fact]
    public async Task Another_code_goes_after_the_wait_and_the_earlier_one_still_books()
    {
        using var client = Api();
        var id = await PendingAsync(client);
        var first = factory.Sms.LastCodeFor(PhoneE164).ShouldNotBeNull();

        var early = await AgainAsync(client, id);
        early.Outcome.ShouldBe(SendAgainOutcomes.TooSoon);
        early.WaitSeconds.ShouldNotBeNull().ShouldBeInRange(1, 60);
        factory.Sms.Messages.Count.ShouldBe(1, "nothing goes before the wait is over");

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        var before = SystemClock.Instance.GetCurrentInstant();
        var sent = await AgainAsync(client, id);

        sent.Outcome.ShouldBe(SendAgainOutcomes.Sent);
        sent.WaitSeconds.ShouldNotBeNull().ShouldBeInRange(50, 60);
        var left = InstantPattern.ExtendedIso.Parse(sent.ExpiresAt.ShouldNotBeNull()).Value - before;
        left.ShouldBeInRange(PhoneVerificationRules.Lifetime - Duration.FromSeconds(1), PhoneVerificationRules.Lifetime + Duration.FromSeconds(30));
        sent.AppointmentId.ShouldBeNull();
        factory.Sms.Messages.Select(m => m.ToE164).ShouldBe([PhoneE164, PhoneE164]);

        (await VerifyAsync(client, id, first)).Outcome.ShouldBe(VerifyOutcomes.Booked);
        (await AppointmentsAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task After_the_hours_three_codes_no_more_go_and_the_last_one_says_so()
    {
        using var client = Api();
        var id = await PendingAsync(client);
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        (await AgainAsync(client, id)).WaitSeconds.ShouldNotBeNull();
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        var last = await AgainAsync(client, id);
        (last.Outcome, last.WaitSeconds).ShouldBe((SendAgainOutcomes.Sent, (int?)null), "the third is the last for now");

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        var refused = await AgainAsync(client, id);
        (refused.Outcome, refused.WaitSeconds).ShouldBe((SendAgainOutcomes.LimitReached, (int?)null));
        factory.Sms.Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);

        (await VerifyAsync(client, id, factory.Sms.LastCodeFor(PhoneE164)!)).Outcome.ShouldBe(VerifyOutcomes.Booked, "the codes already sent still work");
    }

    [Fact]
    public async Task Codes_asked_for_from_the_start_count_towards_the_same_hour()
    {
        using var client = Api();
        await PendingAsync(client);
        await PendingAsync(client);
        var id = await PendingAsync(client);
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        var refused = await AgainAsync(client, id);

        (refused.Outcome, refused.WaitSeconds).ShouldBe((SendAgainOutcomes.LimitReached, (int?)null));
        factory.Sms.Messages.Count.ShouldBe(PhoneVerificationRules.MaxCodesPerPhone);
    }

    [Fact]
    public async Task An_expired_code_is_replaced()
    {
        using var client = Api();
        var id = await PendingAsync(client);
        var old = factory.Sms.LastCodeFor(PhoneE164)!;
        await factory.LetTimePassAsync(_studio.Id, PhoneVerificationRules.Lifetime);
        (await VerifyAsync(client, id, old)).Outcome.ShouldBe(VerifyOutcomes.Expired);

        (await AgainAsync(client, id)).Outcome.ShouldBe(SendAgainOutcomes.Sent);

        (await VerifyAsync(client, id, factory.Sms.LastCodeFor(PhoneE164)!)).Outcome.ShouldBe(VerifyOutcomes.Booked);
    }

    [Fact]
    public async Task An_attempt_out_of_tries_has_ended_and_one_that_booked_names_the_visit()
    {
        using var client = Api();
        var spent = await PendingAsync(client);
        var code = factory.Sms.LastCodeFor(PhoneE164)!;
        for (var i = 0; i < PhoneVerificationRules.MaxAttempts; i++)
        {
            await VerifyAsync(client, spent, code == "000000" ? "111111" : "000000");
        }

        await factory.LetTimePassAsync(_studio.Id, AMinute);
        (await AgainAsync(client, spent)).ShouldBe(new SendAgainResponse(SendAgainOutcomes.Ended));
        factory.Sms.Messages.Count.ShouldBe(1, "a new code never buys new tries");

        // The answer to the right code was lost on the way: the app asks for another, and learns the visit is booked.
        var booked = await PendingAsync(client);
        var visit = (await VerifyAsync(client, booked, factory.Sms.LastCodeFor(PhoneE164)!)).AppointmentId.ShouldNotBeNull();
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        (await AgainAsync(client, booked)).ShouldBe(new SendAgainResponse(SendAgainOutcomes.Booked, AppointmentId: visit));
        factory.Sms.Messages.Count(m => m.Body.Contains("code", StringComparison.OrdinalIgnoreCase)).ShouldBe(2);
    }

    [Fact]
    public async Task Pressed_several_times_at_once_one_code_goes()
    {
        using var client = Api();
        var id = await PendingAsync(client);
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => AgainAsync(client, id)));

        answers.Count(a => a.Outcome == SendAgainOutcomes.Sent).ShouldBe(1);
        answers.Count(a => a.Outcome == SendAgainOutcomes.TooSoon).ShouldBe(3);
        factory.Sms.Messages.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Another_salons_attempt_an_unknown_one_and_one_for_something_else_are_not_found()
    {
        using var client = Api();
        using var other = Api(host: HostB);
        var id = await PendingAsync(client);
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        await ShouldBeProblemAsync(await PostAgainAsync(other, id), HttpStatusCode.NotFound, "notFound");
        await ShouldBeProblemAsync(await PostAgainAsync(client, Guid.NewGuid()), HttpStatusCode.NotFound, "notFound");
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().PhoneVerifications.ExecuteUpdateAsync(s => s.SetProperty(v => v.Purpose, PhoneVerificationPurpose.Waitlist));
        }

        await ShouldBeProblemAsync(await PostAgainAsync(client, id), HttpStatusCode.NotFound, "notFound");
        factory.Sms.Messages.Count.ShouldBe(1);
    }

    [Fact]
    public async Task It_counts_as_a_request_for_a_code_and_takes_json_only()
    {
        using var limited = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["PublicBooking:SmsCodeRateLimit:PermitLimit"] = "2" })));
        using var client = Api(limited);
        var id = await PendingAsync(client);
        (await AgainAsync(client, id)).Outcome.ShouldBe(SendAgainOutcomes.TooSoon);

        var third = await PostAgainAsync(client, id);
        await ShouldBeProblemAsync(third, (HttpStatusCode)429, "tooManyCodes");
        third.Headers.RetryAfter.ShouldNotBeNull();

        // What a form or a script of another site can send without the browser asking first: refused.
        using var open = Api();
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        (await open.PostAsync(new Uri(BookingApi.Again(id), UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        ((int)(await open.PostAsync(new Uri(BookingApi.Again(id), UriKind.Relative), null)).StatusCode).ShouldBeInRange(400, 415);
        factory.Sms.Messages.ShouldBeEmpty("the limited host has a sender of its own, and this one sent nothing");
    }

    [Fact]
    public async Task A_known_and_an_unknown_number_get_the_same_answers()
    {
        await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", PhoneE164);
        using var client = Api();
        var known = await PendingAsync(client);
        var unknown = await PendingAsync(client, "07700 900456");
        await factory.LetTimePassAsync(_studio.Id, AMinute);

        var first = await AgainAsync(client, known);
        var second = await AgainAsync(client, unknown);

        (first.Outcome, first.AppointmentId).ShouldBe((second.Outcome, second.AppointmentId));
        Math.Abs(first.WaitSeconds!.Value - second.WaitSeconds!.Value).ShouldBeLessThanOrEqualTo(5);
        factory.Sms.Messages.Count.ShouldBe(4);
    }

    [Fact]
    public async Task A_code_the_provider_cannot_take_is_a_temporary_problem_that_costs_nothing()
    {
        using var client = Api();
        var id = await PendingAsync(client);
        var first = factory.Sms.LastCodeFor(PhoneE164)!;
        await factory.LetTimePassAsync(_studio.Id, AMinute);
        using var down = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISmsSender>();
            services.AddSingleton<ISmsSender>(sp => new FailingSmsSender(sp.GetRequiredService<RecordingSmsSender>(), 1));
        }));
        using var failing = Api(down);

        var problem = await ShouldBeProblemAsync(await PostAgainAsync(failing, id), HttpStatusCode.ServiceUnavailable, "tooManyCodes");

        problem.Message.ShouldBe("We could not send your code just now. Please try again in a moment.");
        (await AgainAsync(failing, id)).Outcome.ShouldBe(SendAgainOutcomes.Sent, "no wait for a code that never went");
        (await VerifyAsync(client, id, first)).Outcome.ShouldBe(VerifyOutcomes.Booked);
    }

    private async Task<Guid> PendingAsync(HttpClient client, string phone = Phone)
    {
        var response = await client.PostAsJsonAsync(new Uri(BookingApi.Start, UriKind.Relative), Details([new VisitPartRequest(_cutId, _annaId.ToString())], Instant(10, 0)) with { Phone = phone });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<StartBookingResponse>())!.VerificationId.ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> PostAgainAsync(HttpClient client, Guid verificationId)
        => client.PostAsJsonAsync(new Uri(BookingApi.Again(verificationId), UriKind.Relative), new SendAgainRequest());

    private static async Task<SendAgainResponse> AgainAsync(HttpClient client, Guid verificationId)
    {
        var response = await PostAgainAsync(client, verificationId);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SendAgainResponse>())!;
    }
}