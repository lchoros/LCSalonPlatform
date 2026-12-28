using NodaTime;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Web.Framework.Booking.Times;

namespace Salon.Web.Features.Booking.Reschedule;

/// <summary>
/// The "change the time" page behind a client's own link (ADR 0021): the booking as it is, and the times it could move
/// to. <paramref name="Staff"/> is null for the person the visit is with now, <see cref="AnyStaff"/> for "anyone", or a
/// staff id. <paramref name="From"/> is the first of the days shown, as on the booking's time page; without it they are the
/// ones that hold the day asked for, or the visit's own. <paramref name="Tapped"/> is a time that was tapped and could not
/// be had: its day is shown again.
/// </summary>
public sealed record RescheduleQuery(string? Token, LocalDate? Date, string? Staff, LocalDate? From = null, Instant? Tapped = null) : IQuery<RescheduleOptions>
{
    public const string AnyStaff = "any";
}

/// <summary>Moves the booking behind <paramref name="Token"/>; <paramref name="StaffMemberId"/> null means anyone free at that time.</summary>
public sealed record RescheduleCommand(string? Token, Guid? StaffMemberId, Instant NewStart) : ICommand<PublicReschedule>;

public enum RescheduleState
{
    /// <summary>The booking can be moved; days and times are offered.</summary>
    Choose,

    Moved,

    /// <summary>Cancelled, completed or otherwise no longer active.</summary>
    NotActive,

    /// <summary>The visit has started.</summary>
    TooLate,

    /// <summary>A visit of several services (ADR 0095): it cannot be moved online yet; cancelling it and booking again is offered.</summary>
    SeveralServices,

    /// <summary>The free-change period of the salon's cancellation policy is over (ADR 0022).</summary>
    InsideNotice,

    /// <summary>The salon no longer offers the visit's service, so there are no times to move it to; the visit itself stands.</summary>
    NoLongerBookable,

    /// <summary>Unknown or malformed link.</summary>
    Invalid,
}

/// <param name="Appointment">Null only for <see cref="RescheduleState.Invalid"/>.</param>
/// <param name="SelectedStaffId">Null when "anyone" is selected.</param>
public sealed record RescheduleOptions(
    PublicAppointment? Appointment,
    RescheduleState State,
    string SalonName,
    DateTimeZone Zone,
    IReadOnlyList<DayOption> Days,
    LocalDate SelectedDate,
    IReadOnlyList<RescheduleStaff> Staff,
    Guid? SelectedStaffId,
    IReadOnlyList<RescheduleSlot> Slots)
{
    /// <summary>The policy's notice period in hours, for the <see cref="RescheduleState.InsideNotice"/> message.</summary>
    public int FreeChangeHours { get; init; }

    /// <summary>First of the earlier days the arrow leads to; null where there are none.</summary>
    public LocalDate? EarlierFrom { get; init; }

    /// <summary>First of the later days the arrow leads to; null where there are none.</summary>
    public LocalDate? LaterFrom { get; init; }

    public static RescheduleOptions Without(PublicAppointment? appointment, RescheduleState state, string salonName, DateTimeZone zone)
        => new(appointment, state, salonName, zone, [], default, [], null, []);
}

public sealed record RescheduleStaff(Guid Id, string DisplayName);

public sealed record RescheduleSlot(Instant Start, LocalTime LocalStart);