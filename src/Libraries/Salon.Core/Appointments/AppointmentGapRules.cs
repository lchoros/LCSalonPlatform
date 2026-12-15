using NodaTime;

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
}