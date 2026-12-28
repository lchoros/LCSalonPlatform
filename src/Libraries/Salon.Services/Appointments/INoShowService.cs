using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;

namespace Salon.Services.Appointments;

/// <summary>
/// A no-show from the desk's side (ADR 0161): what marking one will do, said before it is done, and taking one back on
/// the day it was marked. Marking itself stays with <see cref="IBookingService"/>.
/// </summary>
public interface INoShowService
{
    /// <summary>What the question says for each of these visits; an id the salon does not own is left out.</summary>
    Task<IReadOnlyDictionary<Guid, NoShowPreview>> PreviewAsync(IReadOnlyCollection<Guid> appointmentIds, CancellationToken cancellationToken = default);

    /// <summary>Whether the visit's no-show can be undone and what that does; null when it is not a no-show.</summary>
    Task<NoShowUndo?> FindUndoAsync(Guid appointmentId, CancellationToken cancellationToken = default);

    /// <summary>The visits of <paramref name="day"/> (salon time) that were marked as a no-show today, in start order.</summary>
    Task<IReadOnlyList<MarkedNoShow>> MarkedTodayAsync(LocalDate day, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the no-show back: the visit returns to the status it had, and an unpaid no-show fee is waived by a new line
    /// on the client's account. All of it or nothing. Throws <see cref="AppointmentNotFoundException"/>, or
    /// <see cref="NoShowUndoRefusedException"/> with the reason; a caller's own transaction has to be rolled back then.
    /// </summary>
    Task<NoShowUndone> UndoAsync(Guid appointmentId, Guid? byUserId, CancellationToken cancellationToken = default);
}

/// <param name="Fee">What the next page will offer to add (ADR 0022), the deposit already taken off; null when nothing is.</param>
/// <param name="DepositHeld">The deposit the salon holds for the visit and keeps unless it is returned (ADR 0023).</param>
/// <param name="FreesTime">True while some of the visit's time is still ahead.</param>
public sealed record NoShowPreview(Money? Fee, Money? DepositHeld, bool FreesTime);

/// <param name="ReturnsTo">The status the visit goes back to; null when the history does not say.</param>
/// <param name="FeeToWaive">The unpaid no-show fee the undo waives; null when there is none.</param>
/// <param name="Refusal">Why it cannot be undone, as far as is known before trying; null when it can.</param>
public sealed record NoShowUndo(Guid AppointmentId, AppointmentStatus? ReturnsTo, Money? FeeToWaive, NoShowUndoRefusal? Refusal);

public sealed record MarkedNoShow(Appointment Visit, NoShowUndo Undo);

/// <param name="Status">The status the visit has again.</param>
/// <param name="FeeWaived">The fee that was waived with it, if any.</param>
public sealed record NoShowUndone(Appointment Visit, AppointmentStatus Status, Money? FeeWaived);

public enum NoShowUndoRefusal
{
    /// <summary>The visit is not a no-show: somebody undid it already, or it never was one.</summary>
    NotNoShow = 1,

    /// <summary>The salon's day on which it was marked has ended.</summary>
    DayOver = 2,

    /// <summary>The history has no row that says when it was marked and what the visit was before.</summary>
    NoRecord = 3,

    /// <summary>The client paid the no-show fee: giving money back is not something to guess at.</summary>
    FeePaid = 4,

    /// <summary>The person has another visit at that time now.</summary>
    TimeTaken = 5,

    /// <summary>The time is promised to a client on the waiting list (ADR 0065).</summary>
    TimeKept = 6,

    /// <summary>The client's details were erased (ADR 0062); a visit must not come back to life for nobody.</summary>
    ClientErased = 7,

    /// <summary>What was paid for the visit was given back (ADR 0168): the visit coming back would count it as paid.</summary>
    MoneyGivenBack = 8,
}