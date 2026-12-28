using System.Globalization;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Booking;

namespace Salon.Mobile.Core.Demo;

/// <summary>
/// The booking API answered from memory, so the screens can be looked at without a web host ("Demo": true,
/// docs/mobile/RUNNING.md). A made-up salon, Studio Lumen in London, with four people and seven services, answering by
/// the server's rules (docs/mobile/BOOKING-API.md): two weeks of days a window, Sundays closed, each person on their
/// own hours and with other clients in the diary; "who with" owed until answered where more than one person offers the
/// service, "anyone" where one person does; with a time tapped, each service's sheet lists only who is free for
/// its own part of the visit; Continue once a time is chosen and every answer is in. The code is always
/// <see cref="RightCode"/>; any other costs an attempt, and five wrong ones end the code. A booked visit takes its
/// people's time. Nothing leaves the phone and nothing is kept after the app closes.
/// </summary>
/// <remarks>
/// In the Core rather than the app: plain C# with nothing from MAUI, so tests/Salon.Tests.Mobile drives the real screen
/// models through a whole booking against it, and the app ships it for demonstrations.
/// </remarks>
public sealed class DemoBookingApi : IBookingApi
{
    /// <summary>The code that books.</summary>
    public const string RightCode = "123456";

    /// <summary>Wrong codes allowed before the code is spent, as on the server.</summary>
    public const int Attempts = 5;

    /// <summary>Codes one number may be sent in an hour, as on the server.</summary>
    public const int CodesPerHour = 3;

    private const int WindowDays = 14;
    private const int HorizonDays = 56;
    private const int StepMinutes = 15;
    private const int NoticeMinutes = 60;
    private const string DateFormat = "yyyy-MM-dd";
    private const string ClockFormat = "HH:mm";
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SendAgainWait = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _clock;
    private readonly TimeSpan _latency;
    private readonly bool _codesByEmail;
    private readonly TimeZoneInfo _zone;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Pending> _pending = [];
    private readonly Dictionary<Guid, BookedVisit> _visits = [];
    private readonly List<(Guid StaffId, DateTime Start, DateTime End)> _taken = [];
    private readonly List<(string Contact, DateTimeOffset At)> _codesSent = [];

    /// <param name="clock">The demo's own now; the phone's zone is never asked, the salon's is.</param>
    /// <param name="codesByEmail">The code goes by email, as on a server with text codes off (ADR 0149); by text otherwise.</param>
    /// <param name="latency">How long each answer takes, so the "on its way" states can be seen; none in tests.</param>
    public DemoBookingApi(TimeProvider? clock = null, TimeSpan latency = default, bool codesByEmail = false)
    {
        _codesByEmail = codesByEmail;
        _clock = clock ?? TimeProvider.System;
        _latency = latency;
        _zone = TimeZoneInfo.TryFindSystemTimeZoneById(Salon.TimeZoneId, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    public static SalonInfo Salon { get; } = new("Studio Lumen", "en-GB", "GBP", "Europe/London", SeveralServices: true, MaxServices: 3, ButtonColour: "purple");

    public static StaffItem Anna { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000001"), "Anna Kowalska", null);

    public static StaffItem Beth { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000002"), "Beth Morgan", null);

    public static StaffItem Chloe { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000003"), "Chloe Evans", null);

    public static StaffItem Daniel { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000004"), "Daniel Price", null);

    // The catalogue as the salon files it (ADR 0101, ADR 0119): Hair holds the colour options itself and two
    // subcategories, Women and Men; then Nails and Brows. The list comes in that order, as the server sends it.
    // Chloe charges £7 more for what is priced "from" (PriceBy), which HighestPrice says.
    public static ServiceItem Cut { get; } = new(
        new Guid("0193a0c0-0000-7000-8000-000000000101"),
        "Ladies' cut and blow-dry",
        "A consultation, a wash with a scalp massage, a precision cut to suit your face and hair type, and a blow-dry " +
        "finish. Please arrive with your hair as you usually wear it, so we can see how it falls.",
        45,
        38m,
        PriceIsFrom: true,
        "Women",
        VariantGroup: null,
        VariantLabel: null,
        IsPopular: true,
        ParentCategoryName: "Hair",
        HighestPrice: 45m);

    public static ServiceItem MensCut { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000105"), "Men's cut", "A cut with clippers and scissors, finished with a wash.", 30, 24m, false, "Men", null, null, false, ParentCategoryName: "Hair");

    public static ServiceItem RootColour { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000102"), "Colour: root touch-up", "Roots only, matched to your colour.", 60, 55m, false, "Hair", "Colour", "Root touch-up", false);

    public static ServiceItem FullColour { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000103"), "Colour: full head", null, 120, 85m, true, "Hair", "Colour", "Full head", false, HighestPrice: 92m);

    public static ServiceItem Balayage { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000104"), "Colour: balayage", null, 180, 140m, true, "Hair", "Colour", "Balayage", false, HighestPrice: 147m);

    public static ServiceItem Manicure { get; } = new(
        new Guid("0193a0c0-0000-7000-8000-000000000201"),
        "Gel manicure",
        "Shaping, cuticle care and a gel colour that lasts up to three weeks.",
        40,
        16m,
        PriceIsFrom: true,
        "Nails",
        null,
        null,
        IsPopular: true,
        PhotoUrl: DemoPictures.Mint,
        HighestPrice: 23m);

    public static ServiceItem Brows { get; } = new(new Guid("0193a0c0-0000-7000-8000-000000000301"), "Brow shape and tint", null, 20, 18m, false, "Brows", null, null, false, PhotoUrl: DemoPictures.Rose);

    public static IReadOnlyList<ServiceItem> Services { get; } = [RootColour, FullColour, Balayage, Cut, MensCut, Manicure, Brows];

    private static IReadOnlyList<StaffItem> Staff { get; } = [Anna, Beth, Chloe, Daniel];

    /// <summary>Who offers what: the brows have one person, so their card has nothing to ask.</summary>
    public static IReadOnlyList<StaffItem> OfferedBy(Guid serviceId)
    {
        if (serviceId == Manicure.Id)
        {
            return [Beth, Chloe];
        }

        return serviceId == Brows.Id ? [Daniel] : [Anna, Beth, Chloe];
    }

    public async Task<ApiResult<ServiceList>> GetServicesAsync(CancellationToken cancellationToken = default)
    {
        await WaitAsync(cancellationToken).ConfigureAwait(false);
        return ApiResult.Ok(new ServiceList(Salon, Services));
    }

    public async Task<ApiResult<Availability>> GetAvailabilityAsync(AvailabilityRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await WaitAsync(cancellationToken).ConfigureAwait(false);

        var problem = ReadVisit(request.Parts, out var parts);
        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        DateOnly? from = null;
        DateOnly? date = null;
        if (request.From is not null && (from = ParseDate(request.From)) is null)
        {
            fields["From"] = ["That is not a day."];
        }

        if (request.Date is not null && (date = ParseDate(request.Date)) is null)
        {
            fields["Date"] = ["That is not a day."];
        }

        if (request.Start is not null && ParseInstant(request.Start) is null)
        {
            fields["Start"] = ["That is not a time."];
        }

        if (problem is not null)
        {
            return Refuse<Availability>(problem);
        }

        if (fields.Count > 0)
        {
            return Refuse<Availability>(Invalid(fields));
        }

        lock (_gate)
        {
            return ApiResult.Ok(Answer(parts, from, date, request.Start));
        }
    }

    public async Task<ApiResult<BookingTerms>> GetTermsAsync(CancellationToken cancellationToken = default)
    {
        await WaitAsync(cancellationToken).ConfigureAwait(false);
        return ApiResult.Ok(new BookingTerms(
            RequiresSmsCode: !_codesByEmail,
            $"I agree to {Salon.Name} sending me news and offers by text message and email. I can withdraw this at any time.",
            "/privacy",
            FreeChangeHours: 24,
            LateCancellationFeePercent: 50m,
            NoShowFeePercent: 100m,
            _codesByEmail ? CodeSentBy.Email : CodeSentBy.Sms));
    }

    public async Task<ApiResult<StartBookingResponse>> StartAsync(StartBookingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await WaitAsync(cancellationToken).ConfigureAwait(false);

        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.FirstName))
        {
            fields["FirstName"] = ["Enter your first name."];
        }

        if (string.IsNullOrWhiteSpace(request.LastName))
        {
            fields["LastName"] = ["Enter your last name."];
        }

        var phone = new string((request.Phone ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (phone.Length < 9 || phone.Length > 15)
        {
            fields["Phone"] = ["Enter a valid mobile number; use the country code for numbers from abroad."];
        }

        if (_codesByEmail && string.IsNullOrWhiteSpace(request.Email))
        {
            fields["Email"] = ["Enter your email address: we email you a code to confirm the booking."];
        }
        else if (!string.IsNullOrWhiteSpace(request.Email) && !IsEmail(request.Email))
        {
            fields["Email"] = ["Enter a valid email address."];
        }

        var problem = ReadVisit(request.Parts, out var parts);
        if (problem is not null && problem.Code != ApiProblemCodes.Validation)
        {
            return Refuse<StartBookingResponse>(problem);
        }

        foreach (var (key, messages) in problem?.Fields ?? new Dictionary<string, string[]>())
        {
            fields[key] = messages;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].Staff is null && !parts[i].Anyone)
            {
                fields[$"Parts[{i}].Staff"] = ["Choose who you would like for each service."];
            }
        }

        var start = ParseInstant(request.Start);
        if (start is null)
        {
            fields["Start"] = ["Choose a time first."];
        }

        if (fields.Count > 0)
        {
            return Refuse<StartBookingResponse>(Invalid(fields));
        }

        lock (_gate)
        {
            var plan = Plan(parts, ToLocal(start!.Value));
            if (plan is null || !IsBookable(ToLocal(start.Value)))
            {
                return Refuse<StartBookingResponse>(409, new ApiProblem(ApiProblemCodes.SlotTaken, "Sorry, that time has just been taken. Please pick another."));
            }

            var now = _clock.GetUtcNow();
            var contact = _codesByEmail ? request.Email!.Trim() : phone;
            if (HadTheHoursCodes(contact, now))
            {
                return Refuse<StartBookingResponse>(429, new ApiProblem(ApiProblemCodes.TooManyCodes, $"We have already sent several codes to this {(_codesByEmail ? "email address" : "number")}. Please wait an hour and try again."));
            }

            _codesSent.Add((contact, now));
            var verificationId = Guid.CreateVersion7();
            _pending[verificationId] = new Pending(parts, ToLocal(start.Value), contact) { SentAt = now, AttemptsLeft = Attempts };
            var wait = (int)SendAgainWait.TotalSeconds;
            return ApiResult.Ok(_codesByEmail
                ? new StartBookingResponse(verificationId, null, null, CodeSentBy.Email, MaskEmail(contact), wait)
                : new StartBookingResponse(verificationId, null, Mask(phone), CodeSentBy.Sms, WaitSeconds: wait));
        }
    }

    public async Task<ApiResult<VerifyResponse>> VerifyAsync(Guid verificationId, VerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await WaitAsync(cancellationToken).ConfigureAwait(false);

        var code = request.Code ?? string.Empty;
        if (code.Length != RightCode.Length || !code.All(char.IsAsciiDigit))
        {
            return Refuse<VerifyResponse>(Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["Code"] = ["Enter the 6-digit code."] }));
        }

        lock (_gate)
        {
            if (!_pending.TryGetValue(verificationId, out var pending))
            {
                return Refuse<VerifyResponse>(404, new ApiProblem(ApiProblemCodes.NotFound, "We could not find this booking."));
            }

            if (pending.AppointmentId is { } booked)
            {
                // The same code again lands on the same booking instead of a second one.
                return ApiResult.Ok(new VerifyResponse(VerifyOutcomes.Booked, booked, pending.AttemptsLeft));
            }

            if (_clock.GetUtcNow() - pending.SentAt > CodeLife)
            {
                return ApiResult.Ok(new VerifyResponse(VerifyOutcomes.Expired, null, 0));
            }

            if (pending.AttemptsLeft <= 0)
            {
                return ApiResult.Ok(new VerifyResponse(VerifyOutcomes.TooManyAttempts, null, 0));
            }

            if (!string.Equals(code, RightCode, StringComparison.Ordinal))
            {
                pending.AttemptsLeft--;
                return ApiResult.Ok(pending.AttemptsLeft > 0
                    ? new VerifyResponse(VerifyOutcomes.WrongCode, null, pending.AttemptsLeft)
                    : new VerifyResponse(VerifyOutcomes.TooManyAttempts, null, 0));
            }

            var plan = Plan(pending.Parts, pending.Start);
            if (plan is null || !IsBookable(pending.Start))
            {
                return ApiResult.Ok(new VerifyResponse(VerifyOutcomes.SlotTaken, null, pending.AttemptsLeft));
            }

            pending.AppointmentId = Book(plan);
            return ApiResult.Ok(new VerifyResponse(VerifyOutcomes.Booked, pending.AppointmentId, pending.AttemptsLeft));
        }
    }

    public async Task<ApiResult<SendAgainResponse>> SendAgainAsync(Guid verificationId, CancellationToken cancellationToken = default)
    {
        await WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (!_pending.TryGetValue(verificationId, out var pending))
            {
                return Refuse<SendAgainResponse>(404, new ApiProblem(ApiProblemCodes.NotFound, "We could not find this booking."));
            }

            if (pending.AppointmentId is { } booked)
            {
                return ApiResult.Ok(new SendAgainResponse(SendAgainOutcomes.Booked, AppointmentId: booked));
            }

            if (pending.AttemptsLeft <= 0)
            {
                return ApiResult.Ok(new SendAgainResponse(SendAgainOutcomes.Ended));
            }

            var now = _clock.GetUtcNow();
            if (HadTheHoursCodes(pending.Contact, now))
            {
                return Answer(SendAgainOutcomes.LimitReached, null);
            }

            var wait = pending.SentAt + SendAgainWait - now;
            if (wait > TimeSpan.Zero)
            {
                return Answer(SendAgainOutcomes.TooSoon, (int)Math.Ceiling(wait.TotalSeconds));
            }

            // The code is always the same one here, so an "earlier" code works as it does on the server.
            pending.SentAt = now;
            _codesSent.Add((pending.Contact, now));
            return Answer(SendAgainOutcomes.Sent, HadTheHoursCodes(pending.Contact, now) ? null : (int)SendAgainWait.TotalSeconds);

            ApiResult<SendAgainResponse> Answer(string outcome, int? waitSeconds)
            {
                return ApiResult.Ok(new SendAgainResponse(outcome, waitSeconds, (pending.SentAt + CodeLife).UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture)));
            }
        }
    }

    public async Task<ApiResult<BookedVisit>> GetVisitAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        await WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            return _visits.TryGetValue(appointmentId, out var visit)
                ? ApiResult.Ok(visit)
                : Refuse<BookedVisit>(404, new ApiProblem(ApiProblemCodes.NotFound, "We could not find this booking."));
        }
    }

    private static ApiResult<T> Refuse<T>(ApiProblem problem)
        where T : class
    {
        return Refuse<T>(problem.Code == ApiProblemCodes.NotFound ? 404 : 400, problem);
    }

    private static ApiResult<T> Refuse<T>(int status, ApiProblem problem)
        where T : class
    {
        return ApiResult.Refused<T>(status, problem);
    }

    private static ApiProblem Invalid(Dictionary<string, string[]> fields)
    {
        return new ApiProblem(ApiProblemCodes.Validation, "Please check what you entered.", fields);
    }

    /// <summary>The visit as asked; a refusal when it cannot be read (validation) or holds what this salon has not (notFound).</summary>
    private static ApiProblem? ReadVisit(IReadOnlyList<VisitPartRequest>? requested, out List<Part> parts)
    {
        parts = [];
        if (requested is null || requested.Count == 0)
        {
            return Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["Parts"] = ["Choose a service first."] });
        }

        if (requested.Count > Salon.MaxServices)
        {
            return Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["Parts"] = [$"A booking can hold up to {Salon.MaxServices} services."] });
        }

        if (requested.Select(p => p.ServiceId).Distinct().Count() != requested.Count)
        {
            return Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["Parts"] = ["Each service can be in a booking once."] });
        }

        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var i = 0; i < requested.Count; i++)
        {
            var service = Services.FirstOrDefault(s => s.Id == requested[i].ServiceId);
            if (service is null)
            {
                return new ApiProblem(ApiProblemCodes.NotFound, "This service is not offered here.");
            }

            var offerers = OfferedBy(service.Id);
            var answer = requested[i].Staff;
            var anyone = string.Equals(answer, BookingApi.AnyStaff, StringComparison.OrdinalIgnoreCase);
            StaffItem? person = null;
            if (answer is not null && !anyone)
            {
                if (!Guid.TryParse(answer, out var id))
                {
                    fields[$"Parts[{i}].Staff"] = ["That is not a person."];
                }
                else
                {
                    // Somebody who does not do this service is no answer: the question is open again.
                    person = offerers.FirstOrDefault(s => s.Id == id);
                }
            }

            // Where one person (or nobody) offers the service there is nothing to ask: the server says "anyone", as on the web.
            anyone |= person is null && offerers.Count <= 1;

            parts.Add(new Part(service, offerers, person, anyone));
        }

        return fields.Count > 0 ? Invalid(fields) : null;
    }

    private Availability Answer(List<Part> parts, DateOnly? askedFrom, DateOnly? askedDate, string? askedStart)
    {
        var today = Today();
        var from = askedFrom is { } f && f > today ? f : today;
        if (from > today.AddDays(HorizonDays - WindowDays))
        {
            from = today.AddDays(HorizonDays - WindowDays);
        }

        var days = Enumerable.Range(0, WindowDays).Select(from.AddDays).ToList();
        var dayItems = days.Select(d => new DayItem(Text(d), Starts(parts, d).Count > 0)).ToList();
        var selected = askedDate is { } a && days.Contains(a)
            ? a
            : days.FirstOrDefault(d => dayItems[days.IndexOf(d)].HasTimes, from);

        var starts = Starts(parts, selected);
        var times = starts.Select(s => new TimeItem(Instant(s), s.ToString(ClockFormat, CultureInfo.InvariantCulture), PartOfDay(s))).ToList();
        var chosen = times.FirstOrDefault(t => string.Equals(t.Start, askedStart, StringComparison.Ordinal));
        var chosenLocal = chosen is null ? (DateTime?)null : starts[times.IndexOf(chosen)];

        var items = new List<VisitPartItem>(parts.Count);
        var clock = chosenLocal;
        foreach (var part in parts)
        {
            var service = part.Service;
            var staff = part.Offerers;
            string? localStart = null;
            string? localEnd = null;
            if (clock is { } begin)
            {
                var end = begin.AddMinutes(service.DurationMinutes);
                localStart = begin.ToString(ClockFormat, CultureInfo.InvariantCulture);
                localEnd = end.ToString(ClockFormat, CultureInfo.InvariantCulture);

                // With a time chosen the sheet offers only who is free for this part; the person chosen stays in sight.
                staff = part.Offerers.Where(s => s.Id == part.Staff?.Id || IsFree(s, begin, end)).ToList();
                clock = end;
            }

            var price = part.Staff is { } person ? PriceBy(service, person) : service.Price;
            items.Add(new VisitPartItem(
                service.Id,
                service.Name,
                service.DurationMinutes,
                price,
                part.Staff is null && service.PriceIsFrom,
                part.Staff?.Id,
                part.Anyone,
                part.NeedsChoice,
                staff,
                localStart,
                localEnd));
        }

        var canContinue = chosen is not null && items.TrueForAll(p => !p.NeedsStaffChoice);
        return new Availability(
            dayItems,
            Text(selected),
            from > today ? Text(from.AddDays(-WindowDays) < today ? today : from.AddDays(-WindowDays)) : null,
            from.AddDays(WindowDays) <= today.AddDays(HorizonDays - WindowDays) ? Text(from.AddDays(WindowDays)) : null,
            times,
            chosen?.Start,
            items,
            items.Sum(p => p.Price),
            items.Exists(p => p.PriceIsFrom),
            items.Sum(p => p.DurationMinutes),
            Salon.Currency,
            canContinue,
            canContinue && Salon.SeveralServices && items.Count < Salon.MaxServices);
    }

    /// <summary>The starts on a day at which the whole visit fits, each part with its own person or someone free.</summary>
    private List<DateTime> Starts(List<Part> parts, DateOnly day)
    {
        var starts = new List<DateTime>();
        if (day.DayOfWeek == DayOfWeek.Sunday)
        {
            return starts;
        }

        for (var minute = 8 * 60; minute < 20 * 60; minute += StepMinutes)
        {
            var start = day.ToDateTime(new TimeOnly(minute / 60, minute % 60));
            if (IsBookable(start) && Plan(parts, start) is not null)
            {
                starts.Add(start);
            }
        }

        return starts;
    }

    /// <summary>Who does each part from a start, one after the other; null when somebody is missing.</summary>
    private List<(Part Part, StaffItem Person, DateTime Start, DateTime End)>? Plan(List<Part> parts, DateTime start)
    {
        var plan = new List<(Part Part, StaffItem Person, DateTime Start, DateTime End)>(parts.Count);
        var clock = start;
        foreach (var part in parts)
        {
            var end = clock.AddMinutes(part.Service.DurationMinutes);
            IReadOnlyList<StaffItem> candidates = part.Staff is { } chosen ? [chosen] : part.Offerers;
            var person = candidates.FirstOrDefault(s => IsFree(s, clock, end));
            if (person is null)
            {
                return null;
            }

            plan.Add((part, person, clock, end));
            clock = end;
        }

        return plan;
    }

    private Guid Book(List<(Part Part, StaffItem Person, DateTime Start, DateTime End)> plan)
    {
        foreach (var (_, person, start, end) in plan)
        {
            _taken.Add((person.Id, start, end));
        }

        var id = Guid.CreateVersion7();
        var first = plan[0];
        var last = plan[^1];
        _visits[id] = new BookedVisit(
            id,
            string.Join(" + ", plan.Select(p => p.Part.Service.Name)),
            string.Join(", ", plan.Select(p => p.Person.Name).Distinct()),
            Instant(first.Start),
            Instant(last.End),
            Text(DateOnly.FromDateTime(first.Start)),
            first.Start.ToString(ClockFormat, CultureInfo.InvariantCulture),
            plan.Sum(p => PriceBy(p.Part.Service, p.Person)),
            Salon.Currency,
            "booked",
            "/v/demo-" + id.ToString("N", CultureInfo.InvariantCulture)[^8..]);
        return id;
    }

    /// <summary>On their hours, not with another client of the made-up diary, not in a visit booked here.</summary>
    private bool IsFree(StaffItem person, DateTime start, DateTime end)
    {
        var (open, close, days) = HoursOf(person);
        var day = DateOnly.FromDateTime(start);
        if (!days.Contains(day.DayOfWeek) || DateOnly.FromDateTime(end.AddTicks(-1)) != day)
        {
            return false;
        }

        if (TimeOnly.FromDateTime(start) < open || TimeOnly.FromDateTime(end) > close)
        {
            return false;
        }

        for (var step = start; step < end; step = step.AddMinutes(StepMinutes))
        {
            if (HasOtherClient(person, step))
            {
                return false;
            }
        }

        return !_taken.Exists(t => t.StaffId == person.Id && t.Start < end && start < t.End);
    }

    /// <summary>The same made-up diary on every call: one 45-minute block in five is somebody else's.</summary>
    private static bool HasOtherClient(StaffItem person, DateTime step)
    {
        var index = Staff.ToList().IndexOf(person);
        var block = ((step.Hour * 60) + step.Minute) / (3 * StepMinutes);
        return (DateOnly.FromDateTime(step).DayNumber * 3 + block + (index * 2)) % 5 == 0;
    }

    private static (TimeOnly Open, TimeOnly Close, DayOfWeek[] Days) HoursOf(StaffItem person)
    {
        DayOfWeek[] weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
        if (person.Id == Beth.Id)
        {
            return (new TimeOnly(10, 0), new TimeOnly(18, 0), [DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday]);
        }

        if (person.Id == Chloe.Id)
        {
            return (new TimeOnly(12, 0), new TimeOnly(20, 0), weekdays);
        }

        if (person.Id == Daniel.Id)
        {
            return (new TimeOnly(9, 0), new TimeOnly(13, 0), [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday, DayOfWeek.Saturday]);
        }

        return (new TimeOnly(9, 0), new TimeOnly(17, 0), [.. weekdays, DayOfWeek.Saturday]);
    }

    /// <summary>Chloe charges more for the services priced "from"; everybody else the service's price.</summary>
    private static decimal PriceBy(ServiceItem service, StaffItem person)
    {
        return service.PriceIsFrom && person.Id == Chloe.Id ? service.Price + 7m : service.Price;
    }

    private static string PartOfDay(DateTime start)
    {
        return start.Hour < 12 ? "morning" : start.Hour < 16 ? "afternoon" : "evening";
    }

    private static string Mask(string digits)
    {
        return "•••• ••• " + digits[^3..];
    }

    private static string MaskEmail(string email)
    {
        return email[0] + "•••" + email[email.IndexOf('@', StringComparison.Ordinal)..];
    }

    private static bool IsEmail(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && email.IndexOf('.', at) > at + 1 && !email.EndsWith('.');
    }

    private static DateOnly? ParseDate(string? text)
    {
        return DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }

    private static DateTimeOffset? ParseInstant(string? text)
    {
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant) ? instant : null;
    }

    private static string Text(DateOnly day)
    {
        return day.ToString(DateFormat, CultureInfo.InvariantCulture);
    }

    private bool HadTheHoursCodes(string contact, DateTimeOffset now)
    {
        _codesSent.RemoveAll(c => now - c.At > TimeSpan.FromHours(1));
        return _codesSent.Count(c => c.Contact == contact) >= CodesPerHour;
    }

    /// <summary>A start an hour from now or later, in the salon's own clock.</summary>
    private bool IsBookable(DateTime localStart)
    {
        return localStart >= ToLocal(_clock.GetUtcNow()).AddMinutes(NoticeMinutes);
    }

    private DateOnly Today()
    {
        return DateOnly.FromDateTime(ToLocal(_clock.GetUtcNow()));
    }

    private DateTime ToLocal(DateTimeOffset instant)
    {
        return TimeZoneInfo.ConvertTimeFromUtc(instant.UtcDateTime, _zone);
    }

    private string Instant(DateTime local)
    {
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _zone);
        return utc.ToString(InstantFormat, CultureInfo.InvariantCulture);
    }

    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        if (_latency > TimeSpan.Zero)
        {
            await Task.Delay(_latency, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>One service of the visit as asked: the person chosen (or the only one), or "anyone".</summary>
    private sealed record Part(ServiceItem Service, IReadOnlyList<StaffItem> Offerers, StaffItem? Staff, bool Anyone)
    {
        public bool NeedsChoice => Staff is null && !Anyone && Offerers.Count > 1;
    }

    /// <summary>A code sent and not yet used up.</summary>
    private sealed record Pending(List<Part> Parts, DateTime Start, string Contact)
    {
        public DateTimeOffset SentAt { get; set; }

        public int AttemptsLeft { get; set; }

        public Guid? AppointmentId { get; set; }
    }
}