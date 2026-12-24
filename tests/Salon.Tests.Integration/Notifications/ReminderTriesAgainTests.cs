using System.Net.Sockets;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Notifications;
using Salon.Tests.Integration.Clients;

namespace Salon.Tests.Integration.Notifications;

/// <summary>
/// A reminder that could not be handed over is tried again (ADR 0152): only on the channel that refused it, a few times
/// and further and further apart, never at night or too close to the visit, and never when the message may have gone.
/// </summary>
public partial class AppointmentReminderTests
{
    private static readonly Duration NextPass = Duration.FromMinutes(5);

    private static SocketException Refused => new((int)SocketError.ConnectionRefused);

    [Fact]
    public async Task A_refused_reminder_goes_out_at_the_next_pass_and_only_once()
    {
        await VisitAsync(Now + Duration.FromHours(24));
        factory.Sms.Failure = Refused;

        (await SendDueAsync(_studio.Id, Now)).ShouldBe(0);
        (await RemindersAsync(_studio.Id)).ShouldHaveSingleItem().Outcome.ShouldBe(ReminderOutcome.Failed);
        factory.Sms.Failure = null;
        (await SendDueAsync(_studio.Id, Now + NextPass)).ShouldBe(1);
        (await SendDueAsync(_studio.Id, Now + (NextPass * 2))).ShouldBe(0);

        factory.Sms.Messages.ShouldHaveSingleItem().Body.ShouldBe("Reminder from Studio 20: Cut on Sat 21 Nov, 14:00. See you then.");
        (await RemindersAsync(_studio.Id)).ShouldHaveSingleItem().Outcome.ShouldBe(ReminderOutcome.Sent);
    }

    [Fact]
    public async Task Only_the_channel_that_refused_is_tried_again()
    {
        var olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Green", "+447700900555", "olivia.green@example.com");
        await VisitAsync(Now + Duration.FromHours(24), clientId: olivia);
        factory.Sms.Failure = Refused;

        (await SendDueAsync(_studio.Id, Now)).ShouldBe(1, "the email went");
        factory.Sms.Failure = null;
        (await SendDueAsync(_studio.Id, Now + NextPass)).ShouldBe(0, "the same visit is not counted twice");

        factory.Sms.Messages.ShouldHaveSingleItem("the text followed");
        factory.Emails.Messages.ShouldHaveSingleItem("and the email was not sent a second time");
    }

    [Fact]
    public async Task It_gives_up_after_five_tries_that_lie_further_and_further_apart()
    {
        await VisitAsync(Now + Duration.FromHours(24));
        factory.Sms.Failure = Refused;
        var tries = new List<int>();

        for (var minute = 0; minute <= 180; minute += 5)
        {
            var before = factory.Sms.Handed;
            await SendDueAsync(_studio.Id, Now + Duration.FromMinutes(minute));
            if (factory.Sms.Handed > before)
            {
                tries.Add(minute);
            }
        }

        tries.ShouldBe([0, 5, 15, 35, 75]);
        (await RemindersAsync(_studio.Id)).ShouldHaveSingleItem().Outcome.ShouldBe(ReminderOutcome.Failed);
    }

    [Fact]
    public async Task A_provider_that_does_not_answer_is_not_tried_again_and_holds_up_nobody_else()
    {
        // The one that times out comes first; the other client's visit is later in the same pass.
        await VisitAsync(Now + Duration.FromHours(22));
        var ed = await VisitSeed.ClientAsync(factory, _studio.Id, "Ed", "Mail", email: "ed.mail@example.com");
        await VisitAsync(Now + Duration.FromHours(24), clientId: ed);
        factory.Sms.Failure = new TaskCanceledException("The request timed out.", new TimeoutException());

        (await SendDueAsync(_studio.Id, Now)).ShouldBe(1, "the email of the other client went out in the same pass");
        factory.Sms.Failure = null;
        (await SendDueAsync(_studio.Id, Now + NextPass)).ShouldBe(0);

        factory.Emails.Messages.ShouldHaveSingleItem();
        factory.Sms.Messages.ShouldBeEmpty("the text may have gone: twice is worse than not at all");
    }

    [Fact]
    public async Task Nothing_is_tried_again_at_night_too_close_to_the_visit_or_for_a_cancelled_one()
    {
        // 20:58: refused two minutes before the quiet hours, which end at 08:00.
        var evening = London.AtStrictly(new LocalDateTime(2026, 11, 20, 20, 58)).ToInstant();
        await VisitAsync(evening + Duration.FromHours(24));
        factory.Sms.Failure = Refused;
        await SendDueAsync(_studio.Id, evening);
        factory.Sms.Failure = null;

        (await SendDueAsync(_studio.Id, evening + NextPass)).ShouldBe(0, "21:03 is quiet");
        (await SendDueAsync(_studio.Id, London.AtStrictly(new LocalDateTime(2026, 11, 21, 8, 0)).ToInstant())).ShouldBe(1, "the morning after");

        factory.Sms.Clear();
        var soon = Now + Duration.FromHours(2);
        await VisitAsync(soon);
        factory.Sms.Failure = Refused;
        await SendDueAsync(_studio.Id, soon - Duration.FromMinutes(32));
        factory.Sms.Failure = null;
        (await SendDueAsync(_studio.Id, soon - Duration.FromMinutes(27))).ShouldBe(0, "less than half an hour before");

        var cancelled = await VisitAsync(Now + Duration.FromHours(26));
        factory.Sms.Failure = Refused;
        await SendDueAsync(_studio.Id, Now + Duration.FromHours(2));
        factory.Sms.Failure = null;
        await SetStatusAsync(cancelled, AppointmentStatus.CancelledByClient);
        (await SendDueAsync(_studio.Id, Now + Duration.FromHours(2) + NextPass)).ShouldBe(0, "cancelled since");
        factory.Sms.Messages.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_next_reminder_takes_the_place_of_one_still_waiting()
    {
        // The day-before reminder is set to three hours, so its tries reach into the moment of the second one.
        await SaveSettingsAsync(_studio.Id, s => s.FirstReminderHours = 3);
        var start = Now + Duration.FromHours(3);
        await VisitAsync(start);
        factory.Sms.Failure = Refused;
        await SendDueAsync(_studio.Id, Now);
        factory.Sms.Failure = null;

        (await SendDueAsync(_studio.Id, start - Duration.FromHours(2))).ShouldBe(1);
        (await SendDueAsync(_studio.Id, start - Duration.FromHours(2) + NextPass)).ShouldBe(0);

        factory.Sms.Messages.ShouldHaveSingleItem("one message, not two");
    }
}