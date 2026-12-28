namespace Salon.Core.Appointments;

/// <summary>What one line of a visit's history says happened (ADR 0091).</summary>
public enum VisitHistoryKind
{
    /// <summary>Booked at the desk.</summary>
    Booked,

    /// <summary>Booked by the client on the salon's booking page.</summary>
    BookedOnline,

    /// <summary>Read in from the diary file of another system.</summary>
    Imported,

    Moved,

    /// <summary>The processing gap of the visit was made longer or shorter (ADR 0135 step 5).</summary>
    GapChanged,

    Confirmed,

    Arrived,

    Completed,

    NoShow,

    /// <summary>A no-show taken back on the day it was marked (ADR 0161).</summary>
    NoShowUndone,

    CancelledByClient,

    CancelledBySalon,
}

/// <summary>
/// Reads the rows the diary already keeps for every booking, move and change of status
/// (<see cref="AppointmentStatusChange"/>, ADR 0012) as the lines of a history a person can read.
/// </summary>
public static class VisitHistoryRules
{
    /// <summary>
    /// The first row of a visit has no status before it: it is the booking, and the visit's source says who made it.
    /// A row that leaves the status as it was is a move, or a change of the gap when its reason says so. Every other row is named by the
    /// status it led to.
    /// </summary>
    public static VisitHistoryKind KindOf(AppointmentStatus? from, AppointmentStatus to, AppointmentSource source, string? reason = null)
    {
        if (from is null)
        {
            return source switch
            {
                AppointmentSource.Online => VisitHistoryKind.BookedOnline,
                AppointmentSource.Import => VisitHistoryKind.Imported,
                _ => VisitHistoryKind.Booked,
            };
        }

        if (from == to)
        {
            // The other row that keeps the status: a change of the visit's processing gap (ADR 0135 step 5).
            return reason == AppointmentGapRules.ChangedReason ? VisitHistoryKind.GapChanged : VisitHistoryKind.Moved;
        }

        // The only way out of a no-show (ADR 0161); the status it leads to is the one the visit had before.
        if (from == AppointmentStatus.NoShow)
        {
            return VisitHistoryKind.NoShowUndone;
        }

        return to switch
        {
            AppointmentStatus.Confirmed => VisitHistoryKind.Confirmed,
            AppointmentStatus.Arrived => VisitHistoryKind.Arrived,
            AppointmentStatus.Completed => VisitHistoryKind.Completed,
            AppointmentStatus.NoShow => VisitHistoryKind.NoShow,
            AppointmentStatus.CancelledByClient => VisitHistoryKind.CancelledByClient,
            AppointmentStatus.CancelledBySalon => VisitHistoryKind.CancelledBySalon,
            _ => VisitHistoryKind.Booked,
        };
    }

    /// <summary>Only a cancellation carries words a person wrote; a move's reason is a marker, not a sentence.</summary>
    public static bool ShowsReason(VisitHistoryKind kind)
        => kind is VisitHistoryKind.CancelledByClient or VisitHistoryKind.CancelledBySalon;
}