using NodaTime;
using Salon.Core.Catalog;

namespace Salon.Core.Appointments;

/// <summary>
/// The processing gap of a visit (ADR 0135): the time inside the service when the client waits (colour develops,
/// a mask settles) and the staff member is free for someone else. A visit's staff time is its two active parts,
/// [Start, GapStart) and [GapEnd, End); the client's time is the whole visit. The gap is written at booking from
/// the service's processing fields and the duration this booking actually takes, and kept on the visit, so later
/// catalogue edits do not reshape visits already in the diary.
/// </summary>
public static class AppointmentGapRules
{
    /// <summary>
    /// The gap of a visit that starts at <paramref name="start"/> and lasts <paramref name="duration"/>:
    /// [start + startsAfter, start + startsAfter + processing). Null when the service has no processing time, or
    /// when the window does not fit inside the duration — a person's own shorter duration (ADR 0018) fails closed:
    /// the visit is then one solid block, as before.
    /// </summary>
    public static (Instant? Start, Instant? End) ForVisit(Instant start, Duration duration, int processingMinutes, int processingStartsAfterMinutes)
    {
        if (processingMinutes <= 0 || processingStartsAfterMinutes < 0)
        {
            return (null, null);
        }

        var windowMinutes = (long)processingStartsAfterMinutes + processingMinutes;
        if (windowMinutes > duration.TotalMinutes)
        {
            return (null, null);
        }

        var gapStart = start.Plus(Duration.FromMinutes(processingStartsAfterMinutes));
        return (gapStart, gapStart.Plus(Duration.FromMinutes(processingMinutes)));
    }

    /// <summary>
    /// The gap of a visit moved to a new start: the same window, the same length, relative to the new start.
    /// Null when the visit has no gap.
    /// </summary>
    public static (Instant? Start, Instant? End) Shifted(Instant? gapStart, Instant? gapEnd, Instant oldStart, Instant newStart)
    {
        if (gapStart is null || gapEnd is null)
        {
            return (null, null);
        }

        var moved = newStart.Plus(gapStart.Value - oldStart);
        return (moved, moved.Plus(gapEnd.Value - gapStart.Value));
    }

    /// <summary>
    /// A visit's staff time (ADR 0135): everything between its start and its end that is not the processing gap, so
    /// <c>[start, gapStart)</c> and <c>[gapEnd, end)</c>. <paramref name="end"/> is whatever the diary counts as taken,
    /// the end of the visit plus the buffer the salon keeps after it. A visit with no gap — or with a gap that does not
    /// sit inside it — is one solid block, exactly as before ADR 0135.
    /// </summary>
    public static IReadOnlyList<Interval> StaffTime(Instant start, Instant end, Instant? gapStart, Instant? gapEnd)
    {
        if (gapStart is not { } from || gapEnd is not { } to || from < start || to > end)
        {
            return [new Interval(start, end)];
        }

        var parts = new List<Interval>(2);
        if (from > start)
        {
            parts.Add(new Interval(start, from));
        }

        if (to < end)
        {
            parts.Add(new Interval(to, end));
        }

        // A window that covers the whole visit leaves nothing of the staff member's own; that is not a gap, so the
        // visit stays one block rather than becoming free for everybody.
        return parts.Count == 0 ? [new Interval(start, end)] : parts;
    }

    /// <summary>
    /// How many whole minutes of a person's time a visit takes (ADR 0135): its <see cref="StaffTime"/>, so the gap is
    /// left out. The dashboard's occupancy and the report's utilisation count this, or a visit booked into another's
    /// gap would count the same hour twice.
    /// </summary>
    public static int StaffMinutes(Instant start, Instant end, Instant? gapStart, Instant? gapEnd)
        => (int)Math.Round(StaffTime(start, end, gapStart, gapEnd).Sum(p => p.Duration.TotalMinutes));

    /// <summary>The marker on the history row a change of the gap writes (ADR 0135 step 5); a move writes "Moved".</summary>
    public const string ChangedReason = "GapChanged";

    /// <summary>The shortest gap one visit may be given; shorter than that is no processing time.</summary>
    public const int MinLengthMinutes = 5;

    /// <summary>The lengths a gap may be given on one visit: five minutes to the service limit, in steps of five.</summary>
    public static IReadOnlyList<int> LengthChoices { get; } =
        [.. Enumerable.Range(1, ServiceRules.MaxProcessingMinutes / MinLengthMinutes).Select(i => i * MinLengthMinutes)];

    /// <summary>Whether a visit's gap may be made <paramref name="minutes"/> long (ADR 0135 step 5).</summary>
    public static bool IsLengthAllowed(int minutes)
        => minutes is >= MinLengthMinutes and <= ServiceRules.MaxProcessingMinutes && minutes % MinLengthMinutes == 0;

    /// <summary>
    /// A visit with its gap made <paramref name="gapMinutes"/> long (ADR 0135 step 5): the gap starts where it did, the
    /// second part moves with the gap's end, and so does the visit's end. Null when the visit has no gap.
    /// </summary>
    public static (Instant GapEnd, Instant End)? Resized(Instant end, Instant? gapStart, Instant? gapEnd, int gapMinutes)
    {
        if (gapStart is not { } from || gapEnd is not { } to)
        {
            return null;
        }

        var newGapEnd = from.Plus(Duration.FromMinutes(gapMinutes));
        return (newGapEnd, end.Plus(newGapEnd - to));
    }
}