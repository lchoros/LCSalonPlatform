using NodaTime;
using Salon.Core.Appointments;
using static Salon.Core.Appointments.AppointmentStatus;

namespace Salon.Tests.Unit.Appointments;

/// <summary>ADR 0161: the one way out of a no-show, back to the status before it, on the salon's day it was marked.</summary>
public class NoShowUndoTests
{
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly DateTimeZone Warsaw = DateTimeZoneProviders.Tzdb["Europe/Warsaw"];
    private static readonly Instant Marked = Instant.FromUtc(2026, 12, 28, 10, 30);
    private static readonly Guid UserId = Guid.Parse("0190a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");

    [Theory]
    [InlineData(Booked)]
    [InlineData(Confirmed)]
    public void A_no_show_goes_back_to_the_status_before_it_and_leaves_a_row(AppointmentStatus before)
    {
        var visit = NoShowVisit();
        var now = Marked + Duration.FromHours(2);

        var change = AppointmentStateMachine.UndoNoShow(visit, Row(visit, before, NoShow, Marked), now, London, UserId);

        visit.Status.ShouldBe(before);
        (change.From, change.To, change.At, change.ByUserId).ShouldBe((NoShow, before, now, UserId));
        (change.TenantId, change.AppointmentId).ShouldBe((visit.TenantId, visit.Id));
        VisitHistoryRules.KindOf(change.From, change.To, AppointmentSource.Online).ShouldBe(VisitHistoryKind.NoShowUndone);
    }

    [Theory]
    [InlineData(Booked)]
    [InlineData(Confirmed)]
    [InlineData(Arrived)]
    [InlineData(Completed)]
    [InlineData(CancelledByClient)]
    [InlineData(CancelledBySalon)]
    public void A_visit_that_is_not_a_no_show_is_left_alone(AppointmentStatus status)
    {
        var visit = NoShowVisit();
        visit.Status = status;

        Should.Throw<InvalidAppointmentTransitionException>(() => AppointmentStateMachine.UndoNoShow(visit, Row(visit, Booked, NoShow, Marked), Marked, London, UserId));

        visit.Status.ShouldBe(status);
    }

    [Fact]
    public void A_row_of_another_visit_or_one_that_did_not_mark_a_no_show_undoes_nothing()
    {
        var visit = NoShowVisit();

        Should.Throw<InvalidAppointmentTransitionException>(() => AppointmentStateMachine.UndoNoShow(visit, Row(NoShowVisit(), Booked, NoShow, Marked), Marked, London, UserId));
        Should.Throw<InvalidAppointmentTransitionException>(() => AppointmentStateMachine.UndoNoShow(visit, Row(visit, Booked, Confirmed, Marked), Marked, London, UserId));
        Should.Throw<InvalidAppointmentTransitionException>(() => AppointmentStateMachine.UndoNoShow(visit, Row(visit, null, NoShow, Marked), Marked, London, UserId));

        visit.Status.ShouldBe(NoShow);
    }

    [Fact]
    public void The_day_is_the_salons_own_and_ends_at_its_midnight()
    {
        // Half past eleven at night in London (23:30) is already the next day in Warsaw.
        var late = Instant.FromUtc(2026, 12, 28, 22, 30);
        var later = Instant.FromUtc(2026, 12, 28, 23, 30);

        NoShowUndoRules.IsSameDay(late, later, London).ShouldBeTrue();
        NoShowUndoRules.IsSameDay(late, later, Warsaw).ShouldBeFalse();
        NoShowUndoRules.IsSameDay(late, Instant.FromUtc(2026, 12, 29, 0, 0), London).ShouldBeFalse();

        // In summer London's midnight is 23:00 UTC.
        NoShowUndoRules.IsSameDay(Instant.FromUtc(2026, 7, 1, 22, 59), Instant.FromUtc(2026, 7, 1, 23, 0), London).ShouldBeFalse();

        var visit = NoShowVisit();
        Should.Throw<InvalidAppointmentTransitionException>(() => AppointmentStateMachine.UndoNoShow(visit, Row(visit, Booked, NoShow, late), later, Warsaw, UserId));
        visit.Status.ShouldBe(NoShow);
    }

    [Fact]
    public void The_marking_is_the_latest_row_that_made_it_a_no_show()
    {
        var visit = NoShowVisit();
        var second = Row(visit, Confirmed, NoShow, Marked + Duration.FromHours(1));

        NoShowUndoRules.Marking(
        [
            second,
            Row(visit, null, Booked, Marked - Duration.FromDays(1)),
            Row(visit, Booked, NoShow, Marked),
            Row(visit, NoShow, Booked, Marked + Duration.FromMinutes(5)),
            Row(visit, Booked, Confirmed, Marked + Duration.FromMinutes(6)),
        ]).ShouldBe(second);
        NoShowUndoRules.Marking([Row(visit, null, Booked, Marked)]).ShouldBeNull();
    }

    private static Appointment NoShowVisit() => new()
    {
        TenantId = Guid.CreateVersion7(),
        ClientId = Guid.CreateVersion7(),
        StaffMemberId = Guid.CreateVersion7(),
        ServiceId = Guid.CreateVersion7(),
        Start = Marked - Duration.FromHours(1),
        End = Marked,
        Status = NoShow,
        Currency = "GBP",
    };

    private static AppointmentStatusChange Row(Appointment visit, AppointmentStatus? from, AppointmentStatus to, Instant at)
        => new() { TenantId = visit.TenantId, AppointmentId = visit.Id, From = from, To = to, At = at };
}
