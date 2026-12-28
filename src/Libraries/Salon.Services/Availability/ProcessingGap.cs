using Salon.Core.Appointments;

namespace Salon.Services.Availability;

/// <summary>
/// Where a service's processing time falls inside it (ADR 0135): the gap runs from
/// <c>start + StartsAfterMinutes</c> to <c>start + StartsAfterMinutes + Minutes</c>. Zero minutes means the service has
/// no processing time and the visit is one solid block, as before. The window is checked against the duration the
/// booking actually takes, so a person's own shorter duration (ADR 0018) fails closed to no gap at all.
/// </summary>
/// <param name="StartsAfterMinutes">How far into the service the gap starts.</param>
/// <param name="Minutes">How long the gap is.</param>
public readonly record struct ProcessingGap(int StartsAfterMinutes, int Minutes)
{
    /// <summary>No processing time: the visit is one block.</summary>
    public static ProcessingGap None { get; } = new(0, 0);

    /// <summary>The gap a booked visit has now, which differs from its service's once it was stretched (ADR 0135 step 5).</summary>
    public static ProcessingGap Of(Appointment visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        return visit is { GapStart: { } start, GapEnd: { } end }
            ? new ProcessingGap((int)(start - visit.Start).TotalMinutes, (int)(end - start).TotalMinutes)
            : None;
    }
}