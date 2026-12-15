using NodaTime;
using Salon.Core.Staff;

namespace Salon.Services.Availability;

/// <summary>
/// Start times that suit the diary (ADR 0111), the pure rule beside <see cref="AvailabilityCalculator"/>. A start is
/// offered when booking it leaves that person no free stretch longer than zero and shorter than the salon's shortest
/// service, before it or after its end (with its buffer). A free stretch runs to the neighbouring busy block (a visit
/// with its buffer, time off, a held time) or to the edge of the working range. The moment a person's busy block ends,
/// and the start of each working range, is offered too, even off the step of the clock. A day the rule would empty
/// while the plain grid has times on it keeps the plain grid. Times in, times out: no database, no clock.
/// </summary>
public static class TidyStarts
{
    /// <summary>As <see cref="AvailabilityCalculator.Slots"/>, with the rule.</summary>
    public static IReadOnlyList<Slot> Slots(AvailabilityRequest request, Duration shortest)
    {
        var plain = AvailabilityCalculator.Slots(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(shortest, Duration.Zero);
        return FallBackByDay(request.Zone, Tidy(request, plain, shortest), plain, s => s.Start);
    }

    /// <summary>As <see cref="AvailabilityCalculator.ForAnyStaff"/>, with the rule: a start goes to somebody it suits.</summary>
    public static IReadOnlyList<Slot> ForAnyStaff(AvailabilityRequest request, Duration shortest)
    {
        var plain = AvailabilityCalculator.Slots(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(shortest, Duration.Zero);
        return FallBackByDay(
            request.Zone,
            AvailabilityCalculator.OnePerStart(request, Tidy(request, plain, shortest)),
            AvailabilityCalculator.OnePerStart(request, plain),
            s => s.Start);
    }

    /// <summary>
    /// The moments one person's time opens up in the requested days: the start of each working range and the end of
    /// each busy block inside one, where their service with its buffer fits from there without touching anything busy,
    /// no sooner than the notice allows and no later than the last bookable day. Ordered, each once. The service is
    /// tested part by part (ADR 0135), so a start inside another visit's processing gap is an opening too.
    /// </summary>
    public static IReadOnlyList<Instant> FlushStarts(AvailabilityRequest request, StaffAvailabilityInput staff)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(staff);
        var earliest = request.Now.Plus(request.MinNotice);
        var lastDay = request.Now.InZone(request.Zone).Date.PlusDays(request.MaxAdvanceDays);
        var duration = staff.ServiceDuration ?? request.ServiceDuration;
        var length = duration.Plus(request.Buffer);
        var found = new SortedSet<Instant>();
        for (var day = request.From; day <= request.To && day <= lastDay; day = day.PlusDays(1))
        {
            if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
            {
                continue;
            }

            foreach (var range in ranges)
            {
                var (from, to) = Edges(request.Zone, day, range);
                foreach (var start in staff.Busy.Select(b => b.End).Where(end => from < end && end < to).Append(from))
                {
                    var parts = AvailabilityCalculator.Parts(start, duration, request.Buffer, request.Gap);
                    if (start >= earliest && start.Plus(length) <= to && start.InZone(request.Zone).Date == day && !staff.Busy.Any(b => parts.Any(part => Overlaps(b, part))))
                    {
                        found.Add(start);
                    }
                }
            }
        }

        return [.. found];
    }

    /// <summary>
    /// Whether taking <paramref name="taken"/> (one or more stretches of one visit, each with its buffer) would leave
    /// this person a free stretch longer than zero and shorter than <paramref name="shortest"/> next to any of them.
    /// Stretches that touch or overlap are one block; a gap between two blocks of the same visit counts like any other.
    /// </summary>
    public static bool LeavesSliver(DateTimeZone zone, StaffAvailabilityInput staff, IReadOnlyList<Interval> taken, Duration shortest)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(staff);
        ArgumentNullException.ThrowIfNull(taken);
        var blocks = Merge(taken);
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var day = block.Start.InZone(zone).Date;
            if (!staff.WorkingRanges.TryGetValue(day.DayOfWeek, out var ranges))
            {
                continue;
            }

            var within = ranges.Select(r => Edges(zone, day, r)).Where(e => e.From <= block.Start && block.End <= e.To).ToList();
            if (within.Count == 0)
            {
                continue;
            }

            var others = staff.Busy.Concat(blocks.Where((_, at) => at != i)).ToList();
            var before = others.Where(b => b.End <= block.Start).Select(b => b.End).Append(within[0].From).Max();
            var after = others.Where(b => b.Start >= block.End).Select(b => b.Start).Append(within[0].To).Min();
            if (IsSliver(block.Start - before, shortest) || IsSliver(after - block.End, shortest))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The tidy answer, except on a local day where it has nothing and the plain answer has something: that day keeps
    /// the plain answer, so the rule alone never closes a day. Ordered by start.
    /// </summary>
    public static IReadOnlyList<T> FallBackByDay<T>(DateTimeZone zone, IReadOnlyList<T> tidy, IReadOnlyList<T> plain, Func<T, Instant> startOf)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(tidy);
        ArgumentNullException.ThrowIfNull(plain);
        ArgumentNullException.ThrowIfNull(startOf);
        var tidyDays = tidy.Select(t => startOf(t).InZone(zone).Date).ToHashSet();
        var emptied = plain.Where(p => !tidyDays.Contains(startOf(p).InZone(zone).Date)).ToList();
        return emptied.Count == 0 ? tidy : [.. tidy.Concat(emptied).OrderBy(startOf)];
    }

    /// <summary>Each person's grid starts and openings that leave no sliver, ordered by start and then by the staff order.</summary>
    private static List<Slot> Tidy(AvailabilityRequest request, IReadOnlyList<Slot> plain, Duration shortest)
    {
        var offered = new List<(Slot Slot, int Order)>();
        for (var order = 0; order < request.Staff.Count; order++)
        {
            var staff = request.Staff[order];
            var duration = staff.ServiceDuration ?? request.ServiceDuration;
            var length = duration.Plus(request.Buffer);
            var starts = plain.Where(s => s.StaffMemberId == staff.StaffMemberId).Select(s => s.Start)
                .Concat(FlushStarts(request, staff))
                .Distinct();
            foreach (var start in starts)
            {
                if (!LeavesSliver(request.Zone, staff, [new Interval(start, start.Plus(length))], shortest))
                {
                    offered.Add((new Slot(staff.StaffMemberId, start, start.Plus(duration)), order));
                }
            }
        }

        return [.. offered.OrderBy(o => o.Slot.Start).ThenBy(o => o.Order).Select(o => o.Slot)];
    }

    private static List<Interval> Merge(IReadOnlyList<Interval> taken)
    {
        var merged = new List<Interval>();
        foreach (var next in taken.OrderBy(t => t.Start))
        {
            if (merged.Count > 0 && next.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = new Interval(last.Start, Instant.Max(last.End, next.End));
            }
            else
            {
                merged.Add(next);
            }
        }

        return merged;
    }

    private static (Instant From, Instant To) Edges(DateTimeZone zone, LocalDate day, TimeRange range)
        => (zone.AtLeniently(day.At(range.Start)).ToInstant(), zone.AtLeniently(day.At(range.End)).ToInstant());

    private static bool IsSliver(Duration gap, Duration shortest) => gap > Duration.Zero && gap < shortest;

    private static bool Overlaps(Interval a, Interval b) => a.Start < b.End && b.Start < a.End;
}