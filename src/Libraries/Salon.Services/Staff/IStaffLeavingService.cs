using NodaTime;
using Salon.Core.Identity;

namespace Salon.Services.Staff;

/// <summary>
/// What a person who leaves the team leaves behind (ADR 0162): their login and the visits still booked with them. A
/// service, not a slice, because the page that says goodbye and the note on the person's own page both ask it.
/// Unlike <see cref="IStaffLoginService"/>, it also reads the link of a person who is already inactive. Everything goes
/// through the tenant filter: another salon's person is not found.
/// </summary>
public interface IStaffLeavingService
{
    /// <summary>The person, active or not, with what is left; null when the salon has no such person.</summary>
    Task<LeavingPerson?> FindAsync(Guid staffMemberId, CancellationToken cancellationToken = default);

    /// <summary>Says whether <paramref name="loginId"/> may be switched off for this person, without writing anything.</summary>
    Task<LoginSwitchOff> CheckLoginAsync(Guid staffMemberId, Guid loginId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Switches the person's login off: signed out everywhere, and it lets go of the person (ADR 0125). Nothing is
    /// written unless <see cref="CheckLoginAsync"/> allows it. The caller has checked that whoever asks may manage
    /// logins. Call it inside a transaction (a command).
    /// </summary>
    Task<LoginSwitchOff> SwitchLoginOffAsync(Guid staffMemberId, Guid loginId, CancellationToken cancellationToken = default);
}

public enum LoginSwitchOff
{
    /// <summary>It may be switched off, was switched off, or was off already.</summary>
    Allowed,

    /// <summary>The login is not this person's, or not any more.</summary>
    NotTheirs,

    /// <summary>The salon's only active owner login stays on (ADR 0076).</summary>
    LastOwner,
}

/// <param name="Login">The login that belongs to the person; null when they never had one, or it let go of them.</param>
/// <param name="VisitCount">Every visit still to come with this person: it holds its time and has not ended.</param>
/// <param name="Visits">The soonest of them, at most <see cref="VisitsShown"/>.</param>
/// <param name="WaitingCount">Clients on the waiting list who asked for this person by name.</param>
public sealed record LeavingPerson(
    Guid StaffMemberId,
    string DisplayName,
    bool IsActive,
    LeavingLogin? Login,
    int VisitCount,
    IReadOnlyList<LeavingVisit> Visits,
    int WaitingCount)
{
    /// <summary>Enough to work through in one go; the count says how many there are in all.</summary>
    public const int VisitsShown = 20;

    public int MoreVisits => VisitCount - Visits.Count;

    public bool LoginIsOn => Login is { IsOn: true };
}

/// <param name="IsLastOwner">The salon's only active owner login: it cannot be switched off.</param>
/// <param name="Managers">Who can switch a login off: the names of the active logins whose role may.</param>
public sealed record LeavingLogin(Guid Id, string DisplayName, Role Role, bool IsOn, bool IsLastOwner, IReadOnlyList<string> Managers);

/// <param name="Start">On the salon's clock.</param>
public sealed record LeavingVisit(Guid AppointmentId, LocalDateTime Start, string ClientName, string ServiceName);
