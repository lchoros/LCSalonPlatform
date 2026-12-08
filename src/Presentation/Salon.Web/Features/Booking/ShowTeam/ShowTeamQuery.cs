using Microsoft.EntityFrameworkCore;
using Salon.Core.Cqrs;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Staff;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Booking.ShowTeam;

/// <summary>The salon's team as a client reads it (ADR 0109). A query: tenant required, no transaction.</summary>
public sealed record ShowTeamQuery : IQuery<TeamPage>;

/// <param name="People">Active people who take bookings, in the salon's order.</param>
public sealed record TeamPage(string SalonName, IReadOnlyList<TeamMember> People);

/// <summary>
/// One person on the team page: only what a client may see. The email, the phone, the login, the commission and the
/// calendar address never leave the database for this page.
/// </summary>
/// <param name="Title">The role line, "Hairdresser"; null when the salon wrote none.</param>
/// <param name="Bio">A few words, plain text with its line breaks; null when none.</param>
/// <param name="PhotoPath">The face (ADR 0088); null shows the letter.</param>
public sealed record TeamMember(Guid Id, string Name, string? Title, string? Bio, string? PhotoPath)
{
    /// <summary>"Anna" for the button "Book with Anna".</summary>
    public string FirstName => StaffProfileRules.FirstName(Name);

    /// <summary>The service list with only this person's services (ADR 0109); a service from there opens their times.</summary>
    public string BookPath => PublicBookingDefaults.BookWithPath(Id);
}

/// <summary>Reads through the tenant filter only: another salon's people are not there to find.</summary>
public sealed class ShowTeamHandler(
    SalonDbContext db,
    IStaffPhotoService photos,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup) : IRequestHandler<ShowTeamQuery, TeamPage>
{
    public async Task<TeamPage> HandleAsync(ShowTeamQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("The team page belongs to a salon, but no salon is set.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
        var people = await db.StaffMembers.AsNoTracking()
            .Where(person => person.IsActive && person.IsBookable)
            .OrderBy(person => person.SortOrder)
            .ThenBy(person => person.DisplayName)
            .Select(person => new { person.Id, person.DisplayName, person.Title, person.Bio })
            .ToListAsync(cancellationToken);
        var versions = await photos.VersionsAsync(cancellationToken);

        return new TeamPage(
            tenant.Name,
            [.. people.Select(person => new TeamMember(person.Id, person.DisplayName, person.Title, person.Bio, StaffPhotoAddress.For(person.Id, versions)))]);
    }
}