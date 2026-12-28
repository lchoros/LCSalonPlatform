using NodaTime;

namespace Salon.Core.Appointments;

/// <summary>
/// When a no-show can be taken back (ADR 0161): on the day it was marked, in the salon's zone, to the status the visit
/// had before. Pure: no clock, no database.
/// </summary>
public static class NoShowUndoRules
{
    /// <summary>
    /// The history row that made the visit a no-show: the latest one, because a visit may have been marked, put back and
    /// marked again. Null when the history does not say (rows of an import or of a hand-made fixture).
    /// </summary>
    public static AppointmentStatusChange? Marking(IEnumerable<AppointmentStatusChange> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return history.Where(IsMarking).OrderBy(c => c.At).ThenBy(c => c.Id).LastOrDefault();
    }

    /// <summary>True for a row that took a visit from a status it can go back to into a no-show.</summary>
    public static bool IsMarking(AppointmentStatusChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change is { From: { } from, To: AppointmentStatus.NoShow } && AppointmentStateMachine.CanTransition(from, AppointmentStatus.NoShow);
    }

    /// <summary>True until the salon's day on which the visit was marked is over, whatever day the visit itself was on.</summary>
    public static bool IsSameDay(Instant markedAt, Instant now, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return markedAt.InZone(zone).Date == now.InZone(zone).Date;
    }
}
