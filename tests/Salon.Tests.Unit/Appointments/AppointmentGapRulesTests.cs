using NodaTime;
using Salon.Core.Appointments;

namespace Salon.Tests.Unit.Appointments;

/// <summary>
/// ADR 0135: the processing gap a visit is given at booking — the service's window inside the duration this booking
/// takes, failing closed when it does not fit — and the gap a moved visit keeps.
/// </summary>
public class AppointmentGapRulesTests
{
    private static readonly Instant Start = Instant.FromUtc(2026, 12, 15, 10, 0);

    [Fact]
    public void A_service_without_processing_time_gives_no_gap()
    {
        var (gapStart, gapEnd) = AppointmentGapRules.ForVisit(Start, Duration.FromMinutes(30), processingMinutes: 0, processingStartsAfterMinutes: 0);

        gapStart.ShouldBeNull();
        gapEnd.ShouldBeNull();
    }

    [Fact]
    public void The_window_sits_inside_the_visit_at_the_service_s_own_offsets()
    {
        var (gapStart, gapEnd) = AppointmentGapRules.ForVisit(Start, Duration.FromMinutes(180), processingMinutes: 60, processingStartsAfterMinutes: 30);

        gapStart.ShouldBe(Start.Plus(Duration.FromMinutes(30)));
        gapEnd.ShouldBe(Start.Plus(Duration.FromMinutes(90)));
    }

    [Fact]
    public void A_window_as_long_as_the_visit_is_allowed_and_leaves_no_staff_time()
    {
        var (gapStart, gapEnd) = AppointmentGapRules.ForVisit(Start, Duration.FromMinutes(90), processingMinutes: 60, processingStartsAfterMinutes: 30);

        gapStart.ShouldBe(Start.Plus(Duration.FromMinutes(30)));
        gapEnd.ShouldBe(Start.Plus(Duration.FromMinutes(90)));
    }

    [Fact]
    public void A_window_that_does_not_fit_fails_closed()
    {
        // A person's own shorter duration (ADR 0018) cannot hold the service's gap: the visit is one solid block.
        var (gapStart, gapEnd) = AppointmentGapRules.ForVisit(Start, Duration.FromMinutes(45), processingMinutes: 60, processingStartsAfterMinutes: 30);

        gapStart.ShouldBeNull();
        gapEnd.ShouldBeNull();
    }

    [Fact]
    public void Negative_or_missing_processing_gives_no_gap()
    {
        var (noProcessing, _) = AppointmentGapRules.ForVisit(Start, Duration.FromMinutes(180), processingMinutes: -5, processingStartsAfterMinutes: 30);
        var (_, noOffset) = AppointmentGapRules.ForVisit(Start, Duration.FromMinutes(180), processingMinutes: 60, processingStartsAfterMinutes: -1);

        noProcessing.ShouldBeNull();
        noOffset.ShouldBeNull();
    }

    [Fact]
    public void A_moved_visit_keeps_its_window_relative_to_the_new_start()
    {
        var gapStart = Start.Plus(Duration.FromMinutes(30));
        var gapEnd = Start.Plus(Duration.FromMinutes(90));
        var newStart = Instant.FromUtc(2026, 12, 15, 14, 0);

        var (movedStart, movedEnd) = AppointmentGapRules.Shifted(gapStart, gapEnd, Start, newStart);

        movedStart.ShouldBe(newStart.Plus(Duration.FromMinutes(30)));
        movedEnd.ShouldBe(newStart.Plus(Duration.FromMinutes(90)));
    }

    [Fact]
    public void A_visit_without_a_gap_moves_without_one()
    {
        var (gapStart, gapEnd) = AppointmentGapRules.Shifted(null, null, Start, Start.Plus(Duration.FromHours(4)));

        gapStart.ShouldBeNull();
        gapEnd.ShouldBeNull();
    }

    [Fact]
    public void A_person_s_time_on_a_visit_with_a_gap_leaves_the_gap_out()
    {
        // ADR 0135: 180 minutes with 60 of processing; the person is busy for 120 of them.
        var end = Start.Plus(Duration.FromMinutes(180));

        AppointmentGapRules.StaffMinutes(Start, end, Start.Plus(Duration.FromMinutes(60)), Start.Plus(Duration.FromMinutes(120))).ShouldBe(120);
    }

    [Fact]
    public void A_person_s_time_on_a_visit_without_a_usable_gap_is_the_whole_visit()
    {
        var end = Start.Plus(Duration.FromMinutes(90));

        AppointmentGapRules.StaffMinutes(Start, end, null, null).ShouldBe(90);
        AppointmentGapRules.StaffMinutes(Start, end, Start.Minus(Duration.FromMinutes(10)), Start.Plus(Duration.FromMinutes(20))).ShouldBe(90, "a gap outside the visit is not a gap");
        AppointmentGapRules.StaffMinutes(Start, end, Start, end).ShouldBe(90, "a gap over the whole visit leaves it one block");
    }

    [Fact]
    public void A_stretched_gap_moves_the_second_part_and_the_end_later()
    {
        // ADR 0135 step 5: 10:00–13:00 with the gap 11:00–12:00; the colour needs 15 minutes more.
        var end = Start.Plus(Duration.FromMinutes(180));
        var gapStart = Start.Plus(Duration.FromMinutes(60));

        var resized = AppointmentGapRules.Resized(end, gapStart, gapStart.Plus(Duration.FromMinutes(60)), 75).ShouldNotBeNull();

        resized.GapEnd.ShouldBe(gapStart.Plus(Duration.FromMinutes(75)));
        resized.End.ShouldBe(end.Plus(Duration.FromMinutes(15)));
    }

    [Fact]
    public void A_shortened_gap_moves_the_second_part_and_the_end_earlier()
    {
        var end = Start.Plus(Duration.FromMinutes(180));
        var gapStart = Start.Plus(Duration.FromMinutes(60));

        var resized = AppointmentGapRules.Resized(end, gapStart, gapStart.Plus(Duration.FromMinutes(60)), 45).ShouldNotBeNull();

        resized.GapEnd.ShouldBe(gapStart.Plus(Duration.FromMinutes(45)));
        resized.End.ShouldBe(end.Minus(Duration.FromMinutes(15)));
    }

    [Fact]
    public void A_visit_without_a_gap_has_none_to_stretch()
        => AppointmentGapRules.Resized(Start.Plus(Duration.FromMinutes(60)), null, null, 30).ShouldBeNull();

    [Theory]
    [InlineData(5, true)]
    [InlineData(75, true)]
    [InlineData(240, true)]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(245, false)]
    public void A_gap_is_five_minutes_to_the_service_limit_in_steps_of_five(int minutes, bool allowed)
    {
        AppointmentGapRules.IsLengthAllowed(minutes).ShouldBe(allowed);
        AppointmentGapRules.LengthChoices.Contains(minutes).ShouldBe(allowed);
    }
}
