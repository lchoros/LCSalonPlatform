namespace Salon.Services.Staff;

/// <summary>
/// Which login belongs to which person of the salon (ADR 0125), kept in <c>StaffMember.UserId</c>. A service, not a
/// slice, because the team-login forms, the team list, the sign-in landing, the menu and "My day" all ask it and none
/// may reference another. Everything goes through the tenant filter: another salon's login or person is not found.
/// Only active people count: a link to somebody who has been turned off reads as no link.
/// </summary>
public interface IStaffLoginService
{
    /// <summary>The active person this login belongs to, or null when it belongs to nobody (or the salon has no such login).</summary>
    Task<LinkedPerson?> FindForLoginAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Every active person in display order, with the login each one already belongs to: the choices of the forms.</summary>
    Task<IReadOnlyList<PersonChoice>> ChoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>Login id → the name of the active person it belongs to, for the team list.</summary>
    Task<IReadOnlyDictionary<Guid, string>> PeopleByLoginAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Says whether <paramref name="userId"/> may belong to <paramref name="staffMemberId"/> (null: to nobody) without
    /// writing anything: the forms ask first, so a refused link changes nothing else either. A null
    /// <paramref name="userId"/> asks for a login that is about to be created.
    /// </summary>
    Task<StaffLinkCheck> CheckAsync(Guid? userId, Guid? staffMemberId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes <paramref name="userId"/> belong to <paramref name="staffMemberId"/>, or to nobody when it is null. The
    /// login lets go of any person it belonged to before. Nothing is written unless the outcome is
    /// <see cref="StaffLinkOutcome.Allowed"/>. Call it inside a transaction (a command).
    /// </summary>
    Task<StaffLinkCheck> LinkAsync(Guid userId, Guid? staffMemberId, CancellationToken cancellationToken = default);
}

/// <summary>The person a login belongs to.</summary>
public sealed record LinkedPerson(Guid StaffMemberId, string DisplayName);

/// <param name="LoginId">The login this person already belongs to, or null.</param>
/// <param name="LoginName">That login's display name.</param>
public sealed record PersonChoice(Guid StaffMemberId, string DisplayName, Guid? LoginId, string? LoginName);

public enum StaffLinkOutcome
{
    /// <summary>The link may be made, or was made.</summary>
    Allowed,

    /// <summary>The salon has no such login (another salon's id reads the same).</summary>
    LoginNotFound,

    /// <summary>The salon has no such active person (another salon's id reads the same).</summary>
    PersonNotFound,

    /// <summary>The person already belongs to another login; that login must let go first.</summary>
    PersonTaken,
}

/// <param name="PersonName">The person asked for, when there is one.</param>
/// <param name="TakenBy">The display name of the login the person already belongs to, for <see cref="StaffLinkOutcome.PersonTaken"/>.</param>
public sealed record StaffLinkCheck(StaffLinkOutcome Outcome, string? PersonName = null, string? TakenBy = null)
{
    public bool IsAllowed => Outcome == StaffLinkOutcome.Allowed;
}