using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Locations;
using Salon.Services.Settings;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Booking.ShowAbout;

/// <summary>The salon's "About us" page as a client reads it (ADR 0108). A query: tenant required, no transaction.</summary>
public sealed record ShowAboutQuery : IQuery<AboutPage>;

/// <param name="Intro">What the owner wrote, plain text with its line breaks; null when nothing.</param>
/// <param name="Amenities">The facilities ticked, in the list's order.</param>
/// <param name="Location">The salon's main location (ADR 0027); null while it has no address.</param>
/// <param name="SocialLink">The one link the owner gave, a whole https address; null for none.</param>
/// <param name="Week">Monday to Sunday, read off the rota of the people who take bookings.</param>
/// <param name="Now">Open or closed at this moment in the salon's time; null when the week has no hours.</param>
/// <param name="Today">The salon's weekday now, marked in the table.</param>
/// <param name="Photos">The salon's photos in the owner's order (ADR 0117); empty when there are none, and then no gallery is shown.</param>
public sealed record AboutPage(
    string SalonName,
    string? Intro,
    IReadOnlyList<Amenities> Amenities,
    SalonLocation? Location,
    string? SocialLink,
    IReadOnlyList<OpeningDay> Week,
    OpenState? Now,
    IsoDayOfWeek Today,
    IReadOnlyList<AboutPhoto> Photos)
{
    public bool HasPhotos => Photos.Count > 0;

    public bool HasHours => OpeningHours.HasHours(Week);

    /// <summary>Something to say under "Contact": an address, or at least the link.</summary>
    public bool HasContact => Location is not null || SocialLink is not null;

    /// <summary>The link as a reader recognises it, "facebook.com/studio20".</summary>
    public string? SocialLinkText => SocialLink is null ? null : AboutRules.LinkText(SocialLink);

    /// <summary>"date" on today's row of the table (<c>aria-current</c>), nothing on the others.</summary>
    public string? Current(OpeningDay day) => day?.Day == Today ? "date" : null;
}

/// <summary>
/// Reads the owner's words through <see cref="ISettingService"/>, the address through <see cref="ILocationService"/> and
/// the rota of active, bookable people through the tenant filter. Time off and one-off changes are not read: the table
/// is the usual week (ADR 0108). The photos come from <see cref="ISalonPhotoService"/> without their bytes (ADR 0117).
/// </summary>
public sealed class ShowAboutHandler(
    SalonDbContext db,
    ISettingService settings,
    ILocationService locations,
    ISalonPhotoService photos,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IClock clock) : IRequestHandler<ShowAboutQuery, AboutPage>
{
    public async Task<AboutPage> HandleAsync(ShowAboutQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("The about page belongs to a salon, but no salon is set.");
        var tenant = await tenantLookup.FindByIdAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
        var about = await settings.LoadAsync<AboutSettings>(cancellationToken);
        var location = await locations.GetMainAsync(cancellationToken);
        var gallery = await photos.ListAsync(cancellationToken);
        var rota = await db.WorkingHours.AsNoTracking()
            .Where(hours => db.StaffMembers.Any(person => person.Id == hours.StaffMemberId && person.IsActive && person.IsBookable))
            .ToListAsync(cancellationToken);

        var week = OpeningHours.Week(rota);
        var now = clock.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb[tenant.TimeZoneId]).LocalDateTime;
        return new AboutPage(
            tenant.Name,
            AboutRules.NormalizeIntro(about.Intro),
            AboutRules.Ticked(about.Amenities),
            location,
            AboutRules.IsSocialLink(about.SocialLink) ? about.SocialLink!.Trim() : null,
            week,
            OpeningHours.At(week, now),
            now.DayOfWeek,
            [.. gallery.Select(photo => new AboutPhoto(SalonPhotoAddress.For(photo.Id, photo.Version), photo.Description))]);
    }
}

/// <summary>One photo of the gallery: the address it is shown from (and opened at, larger) and what it shows, its alt text.</summary>
public sealed record AboutPhoto(string Src, string Alt);
