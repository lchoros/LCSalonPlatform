using NodaTime;
using Salon.Core.Cqrs;
using Salon.Core.Domain;
using Salon.Services.Clients;

namespace Salon.Web.Features.Appointments.BookForClient;

/// <summary>
/// Everything the "book for a client" page needs for its current selection (ADR 0012): client matches for the search
/// box, the chosen client, the active services, the bookable staff and — once a service and a date are chosen — the slots
/// the availability engine offers, already in the salon's zone. A query: no transaction, tenant required.
/// </summary>
/// <param name="Query">What was typed in the client search box; null hides the match list.</param>
/// <param name="StaffMemberId">Null means "any available".</param>
/// <param name="Date">Null means today in the salon's zone.</param>
/// <param name="GapOf">The visit whose processing gap the diary's band came from (ADR 0146); null when the form was opened any other way.</param>
public sealed record BookForClientFormQuery(string? Query, Guid? ClientId, Guid? ServiceId, Guid? StaffMemberId, LocalDate? Date, Guid? GapOf = null) : IQuery<BookForClientForm>;

/// <param name="Query">Echoed in the search box.</param>
/// <param name="ClientMatches">Up to <see cref="BookForClientFormHandler.MaxMatches"/> clients for <paramref name="Query"/>; empty with a query shows the no-match line.</param>
/// <param name="Client">The chosen client, or null when none (or not one of this salon's).</param>
/// <param name="Services">Active services in catalogue order.</param>
/// <param name="Staff">Active, bookable staff in display order.</param>
/// <param name="ServiceId">The chosen service, when it is one of <paramref name="Services"/>.</param>
/// <param name="StaffMemberId">The chosen staff member; null is "any available".</param>
/// <param name="Day">The day the slots are for.</param>
/// <param name="Slots">Free starts for the selection; empty when no service is chosen or nothing is free.</param>
/// <param name="Offering">What the chosen person (or, for "any", the salon) charges and how long it takes (ADR 0018); null until a service is chosen.</param>
public sealed record BookForClientForm(
    string? Query,
    IReadOnlyList<ClientSummary> ClientMatches,
    ClientSummary? Client,
    IReadOnlyList<ServiceOption> Services,
    IReadOnlyList<StaffOption> Staff,
    Guid? ServiceId,
    Guid? StaffMemberId,
    LocalDate Day,
    IReadOnlyList<SlotOption> Slots,
    OfferingSummary? Offering = null)
{
    /// <summary>True once a service is chosen, so the page shows the slot section (with its empty state when nothing is free).</summary>
    public bool ShowSlots => ServiceId is not null;

    /// <summary>The last day the desk books (ADR 0171).</summary>
    public required LocalDate LastDay { get; init; }

    /// <summary>True for a day past <see cref="LastDay"/>: the page says so instead of "no free times".</summary>
    public bool IsTooFar => Day > LastDay;

    /// <summary>
    /// When the chosen day has no free time: the first later day that has one for the same service and person, looked
    /// for over <see cref="BookForClientFormHandler.LookAheadDays"/> days (ADR 0092). Null when there is none either,
    /// or when the day has times.
    /// </summary>
    public LocalDate? NextFreeDay { get; init; }

    /// <summary>The visit the diary's gap band named (ADR 0146), carried through every link and form of the page so the gap
    /// is not lost on the way; kept even when <see cref="Gap"/> is null, because the desk may come back to the gap's day or person.</summary>
    public Guid? GapOf { get; init; }

    /// <summary>The processing gap the desk is booking into, when <see cref="GapOf"/> is a live visit of this salon on the chosen
    /// day and with the chosen person; null otherwise ("anyone" included), and the page then shows no line.</summary>
    public GapWindow? Gap { get; init; }

    /// <summary>True when at least one offered time starts inside <see cref="Gap"/>.</summary>
    public bool GapFits => Slots.Any(s => s.InGap);
}

/// <summary>A visit's processing gap as the desk form shows it (ADR 0146): whose visit, with whom, and when.</summary>
/// <param name="Span">The gap itself; a time starting inside it (start included, end not) is marked.</param>
/// <param name="Start">Where the gap begins, in the salon's zone, for the line.</param>
public sealed record GapWindow(Guid AppointmentId, Guid StaffMemberId, string ClientFirstName, string StaffName, Interval Span, LocalTime Start, LocalTime End)
{
    public int Minutes => (int)Span.Duration.TotalMinutes;
}

/// <summary>The duration and price the slots are for: the chosen person's own, or the list duration and the cheapest price under "any".</summary>
/// <param name="IsFromPrice">True when bookable staff charge differently and no one person is chosen, so the page says "from".</param>
/// <param name="Offered">False when the chosen person does not offer the service; the page then explains instead of listing slots.</param>
/// <param name="StaffName">The chosen person, for the "does not offer" line; null under "any".</param>
public sealed record OfferingSummary(int DurationMinutes, Money Price, bool IsFromPrice, bool Offered, string? StaffName);

/// <param name="DurationMinutes">The list duration; the offering summary shows a person's own.</param>
public sealed record ServiceOption(Guid Id, string Name, int DurationMinutes, decimal Price, string Currency);

public sealed record StaffOption(Guid Id, string DisplayName);

/// <param name="Start">The instant the slot form posts; <see cref="LocalStart"/> is what the button shows.</param>
public sealed record SlotOption(Guid StaffMemberId, string StaffName, Instant Start, LocalTime LocalStart)
{
    /// <summary>True when this time starts inside the gap the form came from, with the gap's own person (ADR 0146).</summary>
    public bool InGap { get; init; }
}

/// <param name="Form">The page state.</param>
/// <param name="Error">A refused booking (slot taken meanwhile), already localized.</param>
public sealed record BookForClientViewModel(BookForClientForm Form, string? Error)
{
    /// <summary>True when the times were asked for without a service: the field is marked and says so.</summary>
    public bool ServiceMissing { get; init; }
}