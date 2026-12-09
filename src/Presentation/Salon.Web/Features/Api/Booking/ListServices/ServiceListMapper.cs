using Salon.Api.Contracts.Booking;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Settings;
using Salon.Services.Catalog;
using Salon.Services.Tenancy;
using Salon.Web.Framework.Ui;

namespace Salon.Web.Features.Api.Booking.ListServices;

/// <summary>The catalogue's entries as the app's list: one item per service, the options of one service sharing their group's title.</summary>
public static class ServiceListMapper
{
    /// <param name="severalServices">Whether a booking here may hold more than one service (<c>IVisitBasket.IsOpen</c>, ADR 0095).</param>
    /// <param name="photoVersions">The version of each service's picture (<c>IServicePhotoService.VersionsAsync</c>); a service not in it has none.</param>
    /// <param name="photoUrl">The absolute address of a picture path on the salon's host.</param>
    /// <param name="buttonColour">The salon's <c>LookSettings.ButtonColour</c> as saved (ADR 0105); sent as the layout's <c>data-accent</c> is, purple when it is not on offer.</param>
    public static ServiceList Map(
        TenantInfo tenant,
        bool severalServices,
        IReadOnlyList<CatalogueEntry> entries,
        IReadOnlyDictionary<Guid, PriceSpan> spans,
        IReadOnlyDictionary<Guid, string> photoVersions,
        Func<string, string> photoUrl,
        string? buttonColour)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(spans);
        ArgumentNullException.ThrowIfNull(photoVersions);
        ArgumentNullException.ThrowIfNull(photoUrl);
        var salon = new SalonInfo(tenant.Name, tenant.Culture, tenant.Currency, tenant.TimeZoneId, severalServices, severalServices ? VisitRules.MaxServices : 1, ButtonColours.Normalize(buttonColour));
        return new ServiceList(salon, [.. entries.SelectMany(e => e.Services.Select(s => Item(e, s, spans, photoVersions, photoUrl)))]);
    }

    private static ServiceItem Item(CatalogueEntry entry, Service service, IReadOnlyDictionary<Guid, PriceSpan> spans, IReadOnlyDictionary<Guid, string> photoVersions, Func<string, string> photoUrl)
    {
        var span = spans.GetValueOrDefault(service.Id, new PriceSpan(service.Price, service.Price));
        var photo = ServicePhotoAddress.For(service.Id, photoVersions);
        return new ServiceItem(
            service.Id,
            service.Name,
            service.Description,
            (int)service.Duration.TotalMinutes,
            span.Min,
            span.IsRange,
            entry.Category?.Name,
            entry.IsVariantGroup ? entry.Title : null,
            entry.IsVariantGroup ? service.VariantLabel : null,
            service.IsPopular,
            entry.Parent?.Name,
            photo is null ? null : photoUrl(photo),
            span.IsRange ? span.Max : null);
    }
}