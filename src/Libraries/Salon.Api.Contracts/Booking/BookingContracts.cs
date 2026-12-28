namespace Salon.Api.Contracts.Booking;

// The JSON shapes of the public booking API, /api/v1/booking on a salon's host (ADR 0097, docs/mobile/BOOKING-API.md).
// Plain records with primitive values only, so the web host and the mobile app share one definition and neither
// drags the other's libraries along. Dates are "yyyy-MM-dd" in the salon's zone; instants are ISO-8601 in UTC
// ("2026-11-26T09:45:00Z"); clock times are "HH:mm" in the salon's zone. Money is a decimal with the salon's currency
// code beside it.

/// <summary>Names used in the address and in the JSON, in one place for both sides.</summary>
public static class BookingApi
{
    public const string Root = "/api/v1/booking";
    public const string Services = Root + "/services";
    public const string Availability = Root + "/availability";
    public const string Terms = Root + "/terms";
    public const string Start = Root + "/start";

    /// <summary>The answer "anyone available" for a part of a visit; null means nothing is said yet.</summary>
    public const string AnyStaff = "any";

    public static string Verify(Guid verificationId) => $"{Root}/verify/{verificationId}";

    /// <summary>One more code for the same pending booking (ADR 0172).</summary>
    public static string Again(Guid verificationId) => $"{Verify(verificationId)}/again";

    public static string Visit(Guid appointmentId) => $"{Root}/visits/{appointmentId}";
}

/// <summary>The salon the host belongs to, as far as booking needs to know it.</summary>
/// <param name="SeveralServices">Whether a booking may hold more than one service here (ADR 0095).</param>
/// <param name="MaxServices">The most services one booking may hold.</param>
/// <param name="ButtonColour">
/// The colour the salon gave its buttons on the web (ADR 0105), by name: "purple", "lavender", "sage", "blue", "rose" or
/// "charcoal"; "purple" for a salon that never chose. The shades are the app's own copy of the web's, so a name the app
/// does not know reads as purple. Added by ADR 0122: a server from before it does not send it (null).
/// </param>
public sealed record SalonInfo(string Name, string Culture, string Currency, string TimeZoneId, bool SeveralServices, int MaxServices, string? ButtonColour = null);

/// <summary>One bookable service. Options of one service share <see cref="VariantGroup"/> and differ by <see cref="VariantLabel"/>.</summary>
/// <param name="PriceIsFrom">The people who offer it charge differently; <see cref="Price"/> is the lowest.</param>
/// <param name="CategoryName">The category the service is filed under, a top-level one or a subcategory; null for none.</param>
/// <param name="IsPopular">The salon ticked it to show under "Popular".</param>
/// <param name="ParentCategoryName">
/// The top-level category <see cref="CategoryName"/> sits under when it is a subcategory ("Hair" for a service filed
/// under Hair › Kids, ADR 0101); null for a service in a top-level category or in none. Added by ADR 0119: a server
/// from before it does not send it, and the app then reads every category as a top-level one.
/// </param>
/// <param name="PhotoUrl">
/// The service's picture (ADR 0100), an address on the salon's host as <see cref="StaffItem.PhotoUrl"/> is; null where
/// there is none (the app shows the letter). Added by ADR 0119; a server from before it does not send it.
/// </param>
/// <param name="HighestPrice">
/// Where <see cref="PriceIsFrom"/>, the dearest any of the people who offer it charge, so a row of options can show the
/// range <c>/book</c> shows ("£9.00 – £14.00"); null where there is one price. Added by ADR 0119; a server from before
/// it does not send it.
/// </param>
public sealed record ServiceItem(
    Guid Id,
    string Name,
    string? Description,
    int DurationMinutes,
    decimal Price,
    bool PriceIsFrom,
    string? CategoryName,
    string? VariantGroup,
    string? VariantLabel,
    bool IsPopular,
    string? ParentCategoryName = null,
    string? PhotoUrl = null,
    decimal? HighestPrice = null);

/// <summary>
/// GET services: the salon and every active service, in the salon's own order: each top-level category's own services,
/// then those of each of its subcategories in their order, then the services without a category. The order of the
/// categories and of the subcategories is the order in which they first appear (ADR 0119).
/// </summary>
public sealed record ServiceList(SalonInfo Salon, IReadOnlyList<ServiceItem> Services);

/// <summary>A person who can do a service.</summary>
/// <param name="PhotoUrl">An address on the salon's host, or null where there is no picture.</param>
public sealed record StaffItem(Guid Id, string Name, string? PhotoUrl);

/// <summary>One service of the visit being planned and the answer to "who with".</summary>
/// <param name="Staff">A person's id, <see cref="BookingApi.AnyStaff"/>, or null while nothing is chosen.</param>
public sealed record VisitPartRequest(Guid ServiceId, string? Staff);

/// <summary>POST availability: what the time screen needs for the visit as chosen so far.</summary>
/// <param name="Parts">The services in order, each with its answer; one to <see cref="SalonInfo.MaxServices"/>.</param>
/// <param name="From">First day of the window of days to show; null for today.</param>
/// <param name="Date">The day whose times are wanted; null for the first day that has any.</param>
/// <param name="Start">The time the client tapped, if any; one that is no longer free comes back as not chosen.</param>
public sealed record AvailabilityRequest(IReadOnlyList<VisitPartRequest> Parts, string? From = null, string? Date = null, string? Start = null);

public sealed record DayItem(string Date, bool HasTimes);

/// <param name="PartOfDay">"morning" (before 12:00), "afternoon" (12:00 to 16:00) or "evening".</param>
public sealed record TimeItem(string Start, string LocalTime, string PartOfDay);

/// <summary>One service of the visit as the screen shows it.</summary>
/// <param name="StaffId">The person chosen; null under "anyone" and while the answer is owed.</param>
/// <param name="Anyone">"Anyone available": chosen, or the only thing there is to say.</param>
/// <param name="NeedsStaffChoice">There is a choice of people and the client has not said yet.</param>
/// <param name="Staff">The people to offer: with a time chosen, only those free then.</param>
/// <param name="LocalStart">This service's own start once a time is chosen; null before.</param>
public sealed record VisitPartItem(
    Guid ServiceId,
    string Name,
    int DurationMinutes,
    decimal Price,
    bool PriceIsFrom,
    Guid? StaffId,
    bool Anyone,
    bool NeedsStaffChoice,
    IReadOnlyList<StaffItem> Staff,
    string? LocalStart,
    string? LocalEnd);

/// <summary>The answer to <see cref="AvailabilityRequest"/>.</summary>
/// <param name="EarlierFrom">The <see cref="AvailabilityRequest.From"/> of the window before this one; null at today.</param>
/// <param name="LaterFrom">The one after; null at the salon's booking horizon.</param>
/// <param name="ChosenStart">The tapped time when it is still free; otherwise null.</param>
/// <param name="CanContinue">A time is chosen and every "who with" is answered: the details may be asked for.</param>
/// <param name="CanAddService">The same, and the salon allows another service in this booking.</param>
public sealed record Availability(
    IReadOnlyList<DayItem> Days,
    string SelectedDate,
    string? EarlierFrom,
    string? LaterFrom,
    IReadOnlyList<TimeItem> Times,
    string? ChosenStart,
    IReadOnlyList<VisitPartItem> Parts,
    decimal Total,
    bool TotalIsFrom,
    int TotalMinutes,
    string Currency,
    bool CanContinue,
    bool CanAddService);

/// <summary>GET terms: what the details screen says before the client commits.</summary>
/// <param name="ConsentWording">The exact text beside the marketing tick; recorded with a yes.</param>
/// <param name="PrivacyUrl">The salon's privacy notice, opened in the browser.</param>
/// <param name="CodeSentBy">How the code goes (ADR 0149): <c>sms</c> or <c>email</c>, which then needs the address; null when the salon asks for none.</param>
public sealed record BookingTerms(bool RequiresSmsCode, string ConsentWording, string PrivacyUrl, int FreeChangeHours, decimal LateCancellationFeePercent, decimal NoShowFeePercent, string? CodeSentBy = null);

/// <summary>POST start: the visit and the client's details. Every part's <see cref="VisitPartRequest.Staff"/> is set.</summary>
public sealed record StartBookingRequest(
    IReadOnlyList<VisitPartRequest> Parts,
    string Start,
    string FirstName,
    string LastName,
    string Phone,
    string? Email,
    bool MarketingConsent);

/// <summary>Either a code was sent (<see cref="VerificationId"/>) or, where the salon asks for none, the visit is booked.</summary>
/// <param name="MaskedPhone">Where a texted code went, with most digits hidden; null when it went by email.</param>
/// <param name="CodeSentBy"><c>sms</c> or <c>email</c> (ADR 0149); null when the visit was booked without a code.</param>
/// <param name="MaskedEmail">Where an emailed code went, with the middle of the name hidden.</param>
/// <param name="WaitSeconds">
/// How long before <see cref="BookingApi.Again"/> may send another code; null when no code was sent. Added by ADR 0172: a
/// server from before it does not send it and has no such address, so the app offers "Send again" only where it is set.
/// </param>
public sealed record StartBookingResponse(Guid? VerificationId, Guid? AppointmentId, string? MaskedPhone, string? CodeSentBy = null, string? MaskedEmail = null, int? WaitSeconds = null);

public sealed record VerifyRequest(string Code);

/// <param name="Outcome">One of <see cref="VerifyOutcomes"/>.</param>
/// <param name="AppointmentId">Set when booked: the first appointment of the visit.</param>
public sealed record VerifyResponse(string Outcome, Guid? AppointmentId, int AttemptsLeft);

public static class VerifyOutcomes
{
    public const string Booked = "booked";
    public const string WrongCode = "wrongCode";
    public const string Expired = "expired";
    public const string TooManyAttempts = "tooManyAttempts";
    public const string SlotTaken = "slotTaken";
    public const string NotFound = "notFound";
}

/// <summary>
/// POST verify/{id}/again (ADR 0172): nothing to say yet, so the body is <c>{}</c>. It is asked for all the same: a page of
/// another site cannot post JSON here without the browser asking first.
/// </summary>
public sealed record SendAgainRequest;

/// <param name="Outcome">One of <see cref="SendAgainOutcomes"/>.</param>
/// <param name="WaitSeconds">How long before the next code may be asked for; null when no more can go for now.</param>
/// <param name="ExpiresAt">When the newest code runs out, an instant in UTC; it may have passed. Null once the attempt has ended.</param>
/// <param name="AppointmentId">Set when <see cref="SendAgainOutcomes.Booked"/>: the first appointment of the visit.</param>
public sealed record SendAgainResponse(string Outcome, int? WaitSeconds = null, string? ExpiresAt = null, Guid? AppointmentId = null);

public static class SendAgainOutcomes
{
    /// <summary>Another code is on its way; the earlier ones still work until they run out.</summary>
    public const string Sent = "sent";

    /// <summary>Nothing was sent: the wait is not over.</summary>
    public const string TooSoon = "tooSoon";

    /// <summary>Nothing was sent: the hour's codes are used up. Those already sent still work until they run out.</summary>
    public const string LimitReached = "limitReached";

    /// <summary>The attempt is spent (too many wrong codes, or the time went after the right one): start again from the times.</summary>
    public const string Ended = "ended";

    /// <summary>The code was right already and the visit is booked: the app missed the answer.</summary>
    public const string Booked = "booked";
}

/// <summary>GET visits/{id}: the confirmation of a booked visit.</summary>
/// <param name="ServiceName">Every service of the visit, joined ("Cut + Colour").</param>
/// <param name="ManageUrl">The client's own link on the salon's host, where the visit can be cancelled.</param>
public sealed record BookedVisit(Guid Id, string ServiceName, string StaffName, string Start, string End, string LocalDate, string LocalTime, decimal Price, string Currency, string Status, string ManageUrl);

/// <summary>Every refusal: 400 for what the client can put right, 404, 409 for a time that has just gone, 429.</summary>
/// <param name="Code">A stable word for the app to act on: "validation", "slotTaken", "tooManyCodes", "notFound".</param>
/// <param name="Message">A sentence in the salon's language, fit to show.</param>
/// <param name="Fields">For "validation": the messages by field name ("FirstName", "Phone", …).</param>
public sealed record ApiProblem(string Code, string Message, IReadOnlyDictionary<string, string[]>? Fields = null);