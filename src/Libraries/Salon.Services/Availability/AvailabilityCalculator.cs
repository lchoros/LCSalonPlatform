using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Staff;

namespace Salon.Services.Availability;

/// <summary>
/// The pure availability engine (ADR 0012). A slot starts on a step boundary of the clock inside a working range, the
/// whole <c>[start, end + buffer)</c> lies inside that one range and overlaps no busy interval, the start is no earlier
/// than <c>now + MinNotice</c> and no later than the last bookable day. Local times become instants with
/// <see cref="DateTimeZone.AtLeniently"/>, so a rota that spans a DST gap or overlap never throws; starts that collapse onto
/// the same instant in a gap are reported once.
/// </summary>
/// <remarks>
/// "Overlaps no busy interval" is asked part by part (ADR 0135): a visit's staff time is its two active parts, so a
/// candidate is tested against the parts of the visits already booked, and its own processing gap is not counted as
/// taken. A visit with no processing time is one solid block, and the engine answers exactly as it did before.
/// </remarks>
public static class AvailabilityCalculator
{
    /// <summary>Every slot of every candidate staff member, ordered by start, then by the staff order in the request.</summary>
    public static IReadOnlyList<Slot> Slots(AvailabilityRequest request)
    {
        Validate(request);

        var slots = new List<Slot>();
        foreach (var staff in request.Staff)
        {
            slots.AddRange(SlotsFor(request, staff));
        }

        return [.. slots.OrderBy(s => s.Start).ThenBy(s => IndexOf(request, s.StaffMemberId))];
    }

    /// <summary>
    /// "Any staff": the union of every staff member's slots de-duplicated by start. A start several people can take goes to
    /// the one with the fewest busy intervals on that local day; a tie goes to the staff member listed first.
    /// </summary>
    public static IReadOnlyList<Slot> ForAnyStaff(AvailabilityRequest request) => OnePerStart(request, Slots(request));

    /// <summary>
    /// The choice <see cref="ForAnyStaff"/> makes, over slots already found (by the engine, or by <see cref="TidyStarts"/>):
    /// one slot per start, to the person with the fewest busy intervals that local day, a tie to the one listed first.
    /// </summary>
    internal static IReadOnlyList<Slot> OnePerStart(AvailabilityRequest request, IReadOnlyList<Slot> all)
    {
        var busyByStaffAndDay = new Dictionary<(Guid StaffMemberId, LocalDate Day), int>();
        foreach (var staff in request.Staff)
        {
            foreach (var busy in staff.Busy)
            {
                var key = (staff.StaffMemberId, busy.Start.InZone(request.Zone).Date);
                busyByStaffAndDay[key] = busyByStaffAndDay.GetValueOrDefault(key) + 1;
            }
        }

        return
        [
            .. all
                .GroupBy(s => s.Start)
                .OrderBy(g => g.Key)
                .Select(g => g
                    .OrderBy(s => busyByStaffAndDay.GetValueOrDefault((s.StaffMemberId, s.Start.InZone(request.Zone).Date)))
                    .ThenBy(s => IndexOf(request, s.StaffMemberId))
                    .First()),
        ];
    }

    /// <summary>
    /// Whether one person can hold a visit that starts at <paramref name="start"/> and takes <paramref name="duration"/>,
    /// with <paramref name="buffer"/> after it: every one of its active parts (ADR 0135) overlaps nothing they are busy
    /// with, and the whole visit still lies inside one of their working ranges of that local day. For a part of a visit
    /// that starts where another part ends (ADR 0096), which need not be on a step of the clock.
    /// </summary>
    public static bool IsFree(DateTimeZone zone, StaffAvailabilityInput staff, Instant start, Duration duration, Duration buffer, ProcessingGap gap)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(staff);
        var day = start.InZone(zone).Date;
        if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
        {
            return false;
        }

        var end = start.Plus(duration).Plus(buffer);
        return !Parts(start, duration, buffer, gap).Any(part => staff.Busy.Any(b => Overlaps(b, part)))
            && ranges.Any(r => zone.AtLeniently(day.At(r.Start)).ToInstant() <= start && end <= zone.AtLeniently(day.At(r.End)).ToInstant());
    }

    /// <summary>
    /// A candidate visit's own staff time (ADR 0135): its processing window, worked out from the service's fields and
    /// the duration this booking actually takes, split out of <c>[start, start + duration + buffer)</c>. No processing
    /// time, or a window that does not fit, leaves one solid block.
    /// </summary>
    internal static IReadOnlyList<Interval> Parts(Instant start, Duration duration, Duration buffer, ProcessingGap gap)
    {
        var (gapStart, gapEnd) = AppointmentGapRules.ForVisit(start, duration, gap.Minutes, gap.StartsAfterMinutes);
        return AppointmentGapRules.StaffTime(start, start.Plus(duration).Plus(buffer), gapStart, gapEnd);
    }

    private static IEnumerable<Slot> SlotsFor(AvailabilityRequest request, StaffAvailabilityInput staff)
    {
        var earliestStart = request.Now.Plus(request.MinNotice);
        var lastDay = request.Now.InZone(request.Zone).Date.PlusDays(request.MaxAdvanceDays);
        // The staff member's own duration (ADR 0018) or the service's.
        var duration = staff.ServiceDuration ?? request.ServiceDuration;
        var occupiedTicks = duration.Plus(request.Buffer).BclCompatibleTicks;
        var seen = new HashSet<Instant>();

        for (var day = request.From; day <= request.To && day <= lastDay; day = day.PlusDays(1))
        {
            if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
            {
                continue;
            }

            foreach (var range in ranges.OrderBy(r => r.Start))
            {
                var rangeEnd = day.At(range.End);
                for (var start = FirstStepAtOrAfter(day, range.Start, request.StepMinutes); start.PlusTicks(occupiedTicks) <= rangeEnd; start = start.PlusMinutes(request.StepMinutes))
                {
                    var startInstant = request.Zone.AtLeniently(start).ToInstant();
                    if (startInstant < earliestStart || !seen.Add(startInstant))
                    {
                        continue;
                    }

                    var endInstant = startInstant.Plus(duration);
                    if (Parts(startInstant, duration, request.Buffer, request.Gap).Any(part => staff.Busy.Any(b => Overlaps(b, part))))
                    {
                        continue;
                    }

                    yield return new Slot(staff.StaffMemberId, startInstant, endInstant);
                }
            }
        }
    }

    /// <summary>The first clock-aligned step (minute of day divisible by the step) at or after the range start.</summary>
    private static LocalDateTime FirstStepAtOrAfter(LocalDate day, LocalTime rangeStart, int stepMinutes)
    {
        var minuteOfDay = (rangeStart.Hour * 60) + rangeStart.Minute;
        var hasRemainder = rangeStart.Second != 0 || rangeStart.NanosecondOfSecond != 0 || minuteOfDay % stepMinutes != 0;
        var aligned = hasRemainder ? ((minuteOfDay / stepMinutes) + 1) * stepMinutes : minuteOfDay;
        return day.AtMidnight().PlusMinutes(aligned);
    }

    private static bool Overlaps(Interval a, Interval b) => a.Start < b.End && b.Start < a.End;

    private static int IndexOf(AvailabilityRequest request, Guid staffMemberId)
    {
        for (var i = 0; i < request.Staff.Count; i++)
        {
            if (request.Staff[i].StaffMemberId == staffMemberId)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    private static void Validate(AvailabilityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Zone);
        ArgumentNullException.ThrowIfNull(request.Staff);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.StepMinutes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.ServiceDuration, Duration.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Buffer, Duration.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.MinNotice, Duration.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(request.MaxAdvanceDays);
        if (request.To < request.From)
        {
            throw new ArgumentException("The date range ends before it starts.", nameof(request));
        }

        foreach (var staff in request.Staff)
        {
            if (staff.ServiceDuration is { } own)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(own, Duration.Zero, nameof(request));
            }
        }
    }
}