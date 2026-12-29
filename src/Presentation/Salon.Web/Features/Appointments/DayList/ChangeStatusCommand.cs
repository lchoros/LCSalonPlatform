using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Cqrs;

namespace Salon.Web.Features.Appointments.DayList;

/// <summary>
/// Moves one appointment of the current salon through the state machine (ADR 0012) from a button on the day list. The
/// handler answers rather than throws when the move is not allowed, so the controller can show the day again with a
/// message; an id the salon does not own surfaces as <see cref="Salon.Services.Appointments.AppointmentNotFoundException"/>.
/// </summary>
/// <param name="ByUserId">The signed-in user (the <c>sub</c> claim), recorded on the history row.</param>
/// <param name="CancelledBy">Who is cancelling (ADR 0173); needed for <see cref="AppointmentTransition.Cancel"/> and ignored for every other move.</param>
public sealed record ChangeStatusCommand(Guid AppointmentId, AppointmentTransition Transition, Guid? ByUserId, CancelledBy? CancelledBy = null) : ICommand<ChangeStatusResult>;

/// <summary>Who wants the visit cancelled: it decides about the client's deposit and a late fee, so the desk always says it.</summary>
public enum CancelledBy
{
    /// <summary>The client asked, by phone or in person.</summary>
    Client,
    Salon,
}

/// <param name="Day">The appointment's local day, so the controller can return to the right list.</param>
/// <param name="Succeeded">False when the state machine refused the move; nothing changed then.</param>
/// <param name="From">The status before (and, when refused, still).</param>
/// <param name="To">The status asked for.</param>
/// <param name="FeeProposed">True when the salon's cancellation policy allows a fee for the visit as it is now (ADR 0022).</param>
public sealed record ChangeStatusResult(LocalDate Day, bool Succeeded, AppointmentStatus From, AppointmentStatus To, bool FeeProposed = false);

/// <summary>The buttons on an appointment card; each maps to one target status and one URL segment.</summary>
public enum AppointmentTransition
{
    Confirm,
    Arrived,
    Complete,
    NoShow,
    Cancel,
}

public static class AppointmentTransitions
{
    /// <summary>In button order.</summary>
    public static IReadOnlyList<AppointmentTransition> All { get; } =
        [AppointmentTransition.Confirm, AppointmentTransition.Arrived, AppointmentTransition.Complete, AppointmentTransition.NoShow, AppointmentTransition.Cancel];

    private static readonly Dictionary<string, AppointmentTransition> BySegment = new(StringComparer.Ordinal)
    {
        ["confirm"] = AppointmentTransition.Confirm,
        ["arrived"] = AppointmentTransition.Arrived,
        ["complete"] = AppointmentTransition.Complete,
        ["no-show"] = AppointmentTransition.NoShow,
        ["cancel"] = AppointmentTransition.Cancel,
    };

    /// <summary>True for a step that cannot be taken back with one tap: its button asks first (ADR 0092, ADR 0161).</summary>
    public static bool AsksFirst(AppointmentTransition transition) => transition is AppointmentTransition.Cancel or AppointmentTransition.NoShow;

    /// <summary>The status the transition lands on. The same states can be cancelled by either side.</summary>
    public static AppointmentStatus Target(AppointmentTransition transition, CancelledBy? cancelledBy = null) => transition switch
    {
        AppointmentTransition.Confirm => AppointmentStatus.Confirmed,
        AppointmentTransition.Arrived => AppointmentStatus.Arrived,
        AppointmentTransition.Complete => AppointmentStatus.Completed,
        AppointmentTransition.NoShow => AppointmentStatus.NoShow,
        AppointmentTransition.Cancel => cancelledBy == CancelledBy.Client ? AppointmentStatus.CancelledByClient : AppointmentStatus.CancelledBySalon,
        _ => throw new ArgumentOutOfRangeException(nameof(transition), transition, "Unknown transition."),
    };

    /// <summary>The URL segment of <c>admin/appointments/{id}/{segment}</c>.</summary>
    public static string Segment(AppointmentTransition transition) => BySegment.First(p => p.Value == transition).Key;

    public static bool TryParse(string? segment, out AppointmentTransition transition)
        => BySegment.TryGetValue(segment ?? string.Empty, out transition);

    /// <summary>The value of the two buttons that answer "who is cancelling?"; null for anything else.</summary>
    public static CancelledBy? ParseCancelledBy(string? by) => by switch
    {
        "client" => CancelledBy.Client,
        "salon" => CancelledBy.Salon,
        _ => null,
    };
}