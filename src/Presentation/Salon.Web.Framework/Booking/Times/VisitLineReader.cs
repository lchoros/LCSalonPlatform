using Microsoft.EntityFrameworkCore;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Domain;
using Salon.Data;
using Salon.Services.Catalog;
using Salon.Services.Staff;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Framework.Booking.Times;

/// <summary>
/// The services of a visit as the public booking pages describe it (ADR 0095, ADR 0096): each with the people who
/// offer it and the client's answer to "who with". The time page and the staff step read it the same way.
/// </summary>
public interface IVisitLineReader
{
    /// <summary>
    /// The lines of the visit, the first service first; null when the first service is unknown or no longer active.
    /// <paramref name="extraStaff"/> answers "who with" for each further service, in order: a person's id, "any", or
    /// nothing yet. A further service that is unknown or inactive quietly drops out, like a person who is no longer
    /// bookable or does not offer the service, which is no answer.
    /// </summary>
    Task<VisitLines?> ReadAsync(Guid serviceId, Guid? staffMemberId, bool anyone, IReadOnlyList<Guid>? extraServiceIds, IReadOnlyList<string?>? extraStaff, CancellationToken cancellationToken);
}

/// <param name="Currency">The first service's currency; the visit's total is in it.</param>
public sealed record VisitLines(Guid ServiceId, string ServiceName, string Currency, IReadOnlyList<VisitLine> Lines);

public sealed class VisitLineReader(SalonDbContext db, IServiceOfferingResolver offerings, IStaffPhotoService photos) : IVisitLineReader
{
    public async Task<VisitLines?> ReadAsync(Guid serviceId, Guid? staffMemberId, bool anyone, IReadOnlyList<Guid>? extraServiceIds, IReadOnlyList<string?>? extraStaff, CancellationToken cancellationToken)
    {
        var service = await db.Services.AsNoTracking()
            .Where(s => s.Id == serviceId && s.IsActive)
            .Select(s => new Part(s.Id, s.Name, s.Duration, s.Currency))
            .FirstOrDefaultAsync(cancellationToken);
        if (service is null)
        {
            return null;
        }

        var bookable = await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive && s.IsBookable)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.DisplayName).ThenBy(s => s.Id)
            .Select(s => new StaffOption(s.Id, s.DisplayName))
            .ToListAsync(cancellationToken);
        // The further services of a visit booked as several (ADR 0095), in order.
        var wantedExtras = (extraServiceIds ?? []).Where(id => id != service.Id).Distinct().Take(VisitRules.MaxServices - 1).ToList();
        var foundExtras = await db.Services.AsNoTracking()
            .Where(s => wantedExtras.Contains(s.Id) && s.IsActive)
            .Select(s => new Part(s.Id, s.Name, s.Duration, s.Currency))
            .ToListAsync(cancellationToken);
        var parts = new[] { service }.Concat(wantedExtras.Select(id => foundExtras.FirstOrDefault(s => s.Id == id)).OfType<Part>()).ToList();

        // Someone who does not offer a service is not on its picker at all (ADR 0018); the engine skips them too.
        var bookableIds = bookable.Select(s => s.Id).ToArray();
        var offeredBy = new Dictionary<Guid, IReadOnlyDictionary<Guid, ServiceOffering>>();
        foreach (var part in parts)
        {
            offeredBy[part.Id] = await offerings.ResolveAsync(part.Id, bookableIds, cancellationToken);
        }

        // Faces on the picker (ADR 0088): who has a picture and in which version; the pictures themselves are fetched by the browser.
        var photoVersions = await photos.VersionsAsync(cancellationToken);
        var faces = bookable.Select(s => s with { PhotoPath = StaffPhotoAddress.For(s.Id, photoVersions) }).ToList();

        // Who does each service (ADR 0096): its own answer — a person who offers it, or "anyone". Who with is asked,
        // not assumed (the owner, 2026-11-22), so where there is a choice of people and no answer the line says it is
        // still owed, and that goes for a service added to the visit too: nobody is picked for the client
        // (2026-11-25, late). A person who is no longer bookable, or does not offer the service, is no answer.
        var spans = await offerings.PriceSpansAsync([.. parts.Select(p => p.Id)], cancellationToken);
        var lines = new List<VisitLine>();
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var people = faces.Where(s => offeredBy[part.Id][s.Id].Offers).ToList();
            var token = i == 0 ? null : (extraStaff is { } tokens && i - 1 < tokens.Count ? tokens[i - 1] : null);
            var wanted = i == 0 ? staffMemberId : (Guid.TryParse(token, out var parsed) ? parsed : null);
            var person = wanted is { } id && people.Any(s => s.Id == id) ? wanted : null;
            var any = person is null && (i == 0 ? anyone : string.Equals(token, PublicBookingDefaults.AnyStaff, StringComparison.OrdinalIgnoreCase));

            // One person, or nobody, offers it: there is nothing to ask.
            any |= person is null && people.Count <= 1;
            // The chosen person's own price and duration, or the cheapest with "from" until a person is chosen (ADR 0018).
            var offering = person is { } chosen ? offeredBy[part.Id][chosen] : null;
            var span = spans[part.Id];
            lines.Add(new VisitLine(
                part.Id,
                part.Name,
                offering?.Duration ?? part.Duration,
                offering is null ? new Money(span.Min, part.Currency) : new Money(offering.Price, offering.Currency),
                offering is null && span.IsRange)
            {
                Staff = people,
                StaffId = person,
                Anyone = any,
                Offers = people.ToDictionary(s => s.Id, s => new StaffOffer(new Money(offeredBy[part.Id][s.Id].Price, offeredBy[part.Id][s.Id].Currency), offeredBy[part.Id][s.Id].Duration)),
            });
        }

        return new VisitLines(service.Id, service.Name, service.Currency, lines);
    }

    private sealed record Part(Guid Id, string Name, Duration Duration, string Currency);
}