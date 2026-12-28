using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Booking;
using Salon.Core.Clients;
using Salon.Core.Domain;
using Salon.Core.Messaging;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.Booking;

/// <summary>
/// ADR 0014. The code is generated here, hashed into the row and handed to <see cref="IVerificationCodeSender"/>, by
/// email or by text (ADR 0149); it is never logged and never returned. Every read goes through the tenant filter, so a verification id or a token from another salon simply does
/// not exist here.
/// </summary>
internal sealed class PublicBookingService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    ISettingService settings,
    IAvailabilityService availability,
    IBookingService booking,
    IClientService clients,
    IClientPortalService portal,
    IVerificationCodeSender codes,
    ICodeAttempts attempts,
    IOnlineClientCards cards,
    IDepositTermsService deposits,
    IClock clock,
    ILogger<PublicBookingService> logger) : IPublicBookingService
{
    public async Task<PublicBookingStart> StartAsync(PublicBookingRequest request, string? provenEmail = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = await RequireTenantAsync(cancellationToken).ConfigureAwait(false);

        if (!ClientName.TryNormalise(request.FirstName, out var firstName) || !ClientName.TryNormalise(request.LastName, out var lastName))
        {
            throw new ArgumentException($"First and last name are required and can have at most {Client.NameMaxLength} characters.", nameof(request));
        }

        if (!PhoneNumber.TryNormalise(request.Phone, tenant.Currency, out var phone) || phone is null)
        {
            throw new ArgumentException("The phone number is not valid; use the country code for numbers from abroad.", nameof(request));
        }

        if (!EmailAddress.TryNormalise(request.Email, out var email))
        {
            throw new ArgumentException($"The email must look like name@domain and have at most {Client.EmailMaxLength} characters.", nameof(request));
        }

        var wording = request.MarketingConsent ? RequireWording(request.ConsentWording) : null;
        await RequireActiveServicesAsync(request.AllServiceIds, cancellationToken).ConfigureAwait(false);

        var pending = Pending(tenant.Id, phone, firstName!, lastName!, email, request.MarketingConsent, wording, request.ServiceId, request.StaffMemberId, request.Start, request.ExtraServiceIds, request.ExtraStaffIds);

        var rules = await settings.LoadAsync<BookingSettings>(cancellationToken).ConfigureAwait(false);
        if (!rules.RequireSmsVerification)
        {
            var appointment = await BookPendingAsync(pending, cancellationToken).ConfigureAwait(false);
            return new PublicBookingStart(null, appointment.Id);
        }

        // By email, or by text when the number is already on another client's card (ADR 0149). The limit is
        // per number or per address, whichever the code goes to.
        var channel = await codes.ChannelForAsync(phone, email, cancellationToken).ConfigureAwait(false);
        if (channel == CodeChannel.Email && email is null)
        {
            throw new ArgumentException("An email address is required: the code is sent to it.", nameof(request));
        }

        // The address was proven before, but it is on somebody else's card (ADR 0155): this person proves their number, or
        // one address could book as any number of people. Whoever holds the address may learn that it is known here.
        if (channel == CodeChannel.Email && email == provenEmail && await cards.IsAddressOfSomebodyElseAsync(pending, cancellationToken).ConfigureAwait(false))
        {
            channel = CodeChannel.Text;
        }

        if (channel == CodeChannel.Email && email == provenEmail)
        {
            pending.Channel = channel;
            var card = await cards.FindOrCreateAsync(pending, cancellationToken).ConfigureAwait(false);
            var deposit = await DepositChangeAsync(pending, card.Id, card.Proven, cancellationToken).ConfigureAwait(false);
            if (deposit == DepositChange.Higher && await CanConfirmAsync(pending, card.Id, cancellationToken).ConfigureAwait(false))
            {
                logger.LogInformation("Client {ClientId} of tenant {TenantId} is shown a higher deposit before booking", card.Id, tenant.Id);
                return new PublicBookingStart(null, null) { ClientId = card.Id, Deposit = deposit };
            }

            var booked = await BookPendingAsync(pending, card.Id, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Appointment {AppointmentId} booked for tenant {TenantId} on an address proven before", booked.Id, tenant.Id);
            return new PublicBookingStart(null, booked.Id) { ClientId = card.Proven ? card.Id : null, Deposit = deposit };
        }

        var now = clock.GetCurrentInstant();
        var recent = await db.PhoneVerifications.CodesSentTo(channel, phone, email, now).CountAsync(cancellationToken).ConfigureAwait(false);
        if (recent >= PhoneVerificationRules.MaxCodesPerPhone)
        {
            logger.LogWarning("Verification code refused for tenant {TenantId}: {Channel} already had {Count} codes in the last hour", tenant.Id, channel, recent);
            throw new PhoneVerificationRateLimitedException(channel);
        }

        var code = PhoneVerificationRules.GenerateCode();
        pending.CodeSalt = PhoneVerificationRules.GenerateSalt();
        pending.CodeHash = PhoneVerificationRules.Hash(pending.CodeSalt, code);
        pending.CreatedAt = now;
        pending.ExpiresAt = now.Plus(PhoneVerificationRules.Lifetime);
        pending.Channel = channel;

        // Sent first, stored after (ADR 0120): a code the provider could not take leaves no row to count against the
        // number or to wait for, and nothing holds the time; the client presses the button again.
        await codes.SendAsync(channel, tenant, phone, email, code, PhoneVerificationPurpose.Booking, cancellationToken).ConfigureAwait(false);
        db.PhoneVerifications.Add(pending);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Verification {VerificationId} created for tenant {TenantId}; code sent by {Channel}", pending.Id, tenant.Id, channel);

        return new PublicBookingStart(pending.Id, null);
    }

    public async Task<Guid?> BookForClientAsync(PublicBookingForClientRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = await RequireTenantAsync(cancellationToken).ConfigureAwait(false);
        var wording = request.MarketingConsent ? RequireWording(request.ConsentWording) : null;
        await RequireActiveServicesAsync(request.AllServiceIds, cancellationToken).ConfigureAwait(false);

        // The sign-in is checked here, in the transaction that books: a card that changed its number, was erased or
        // signed out a moment ago books nothing.
        var client = await portal.FindClientAsync(request.ClientId, request.SignedInAt, cancellationToken).ConfigureAwait(false);
        if (client is null)
        {
            logger.LogInformation("Booking as signed-in client {ClientId} refused for tenant {TenantId}: the sign-in no longer stands", request.ClientId, tenant.Id);
            return null;
        }

        if (request.MarketingConsent && !client.MarketingConsent)
        {
            await clients.SetMarketingConsentAsync(client.Id, granted: true, wording, cancellationToken).ConfigureAwait(false);
        }

        // Never stored: the number was proven when the client signed in, so no code is sent and no row is kept.
        var pending = Pending(tenant.Id, client.PhoneE164, client.FirstName, client.LastName, client.Email, request.MarketingConsent, wording, request.ServiceId, request.StaffMemberId, request.Start, request.ExtraServiceIds, request.ExtraStaffIds);
        var appointment = await BookPendingAsync(pending, client.Id, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Signed-in client {ClientId} booked appointment {AppointmentId} for tenant {TenantId} without a code", client.Id, appointment.Id, tenant.Id);
        return appointment.Id;
    }

    public async Task<PendingVerification?> GetVerificationAsync(Guid verificationId, CancellationToken cancellationToken = default)
    {
        // A row made for the waitlist (ADR 0055) is not a booking: here it does not exist.
        var row = await db.PhoneVerifications.AsNoTracking().FirstOrDefaultAsync(v => v.Id == verificationId && v.Purpose == PhoneVerificationPurpose.Booking, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var now = clock.GetCurrentInstant();
        var usable = row.VerifiedAt is null && !PhoneVerificationRules.IsDead(row) && !PhoneVerificationRules.IsExpired(row, now);
        return new PendingVerification(row.Id, row.PhoneE164, PhoneVerificationRules.ServiceOf(row), row.AppointmentId, usable, PhoneVerificationRules.AttemptsLeft(row), row.Channel, row.Email);
    }

    public async Task<PublicBookingVerification> VerifyAndBookAsync(Guid verificationId, string? code, string? provenEmail = null, bool canConfirmDeposit = false, CancellationToken cancellationToken = default)
    {
        var row = await db.PhoneVerifications.FirstOrDefaultAsync(v => v.Id == verificationId && v.Purpose == PhoneVerificationPurpose.Booking, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return new PublicBookingVerification(PublicBookingVerificationOutcome.NotFound);
        }

        if (row.AppointmentId is { } already)
        {
            // A repeated POST (back button, double tap) lands on the same confirmation instead of booking twice.
            return new PublicBookingVerification(PublicBookingVerificationOutcome.Booked, already, ServiceId: row.ServiceId);
        }

        var outcome = await attempts.CheckAsync(row, code, cancellationToken).ConfigureAwait(false);
        switch (outcome)
        {
            case PhoneVerificationOutcome.WrongCode:
            case PhoneVerificationOutcome.TooManyAttempts:
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return new PublicBookingVerification(
                    outcome == PhoneVerificationOutcome.WrongCode ? PublicBookingVerificationOutcome.WrongCode : PublicBookingVerificationOutcome.TooManyAttempts,
                    AttemptsLeft: PhoneVerificationRules.AttemptsLeft(row),
                    ServiceId: row.ServiceId);
            case PhoneVerificationOutcome.Expired:
                return new PublicBookingVerification(PublicBookingVerificationOutcome.Expired, ServiceId: row.ServiceId);
            case PhoneVerificationOutcome.AlreadyVerified when row.AppointmentId is { } meanwhile:
                // The same code posted twice at once: the other one has just booked.
                return new PublicBookingVerification(PublicBookingVerificationOutcome.Booked, meanwhile, ServiceId: row.ServiceId);
            case PhoneVerificationOutcome.AlreadyVerified:
                // Verified earlier but the booking failed (slot taken, or the service switched off); the code has been spent, the client starts again.
                var gone = await SwitchedOffServiceAsync([PhoneVerificationRules.ServiceOf(row), .. row.ExtraServiceIds], cancellationToken).ConfigureAwait(false);
                return new PublicBookingVerification(gone is null ? PublicBookingVerificationOutcome.SlotTaken : PublicBookingVerificationOutcome.NoLongerBookable, ServiceId: row.ServiceId);
            case PhoneVerificationOutcome.Verified:
                break;
            default:
                throw new InvalidOperationException($"Unexpected verification outcome {outcome}.");
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var card = await cards.FindOrCreateAsync(row, cancellationToken).ConfigureAwait(false);
            if (row.Channel == CodeChannel.Text && row.Email is { } address && address == provenEmail)
            {
                await KeepProvenEmailAsync(card.Id, address, cancellationToken).ConfigureAwait(false);
            }

            var deposit = await DepositChangeAsync(row, card.Id, card.Proven, cancellationToken).ConfigureAwait(false);
            if (canConfirmDeposit && deposit == DepositChange.Higher && await CanConfirmAsync(row, card.Id, cancellationToken).ConfigureAwait(false))
            {
                logger.LogInformation("Verification {VerificationId} passed; client {ClientId} is shown a higher deposit before booking", row.Id, card.Id);
                return new PublicBookingVerification(PublicBookingVerificationOutcome.ConfirmDeposit, ServiceId: row.ServiceId, ClientId: card.Id)
                {
                    Deposit = deposit,
                    Chosen = new ChosenVisit(PartsOf(row), row.Start),
                };
            }

            var appointment = await BookPendingAsync(row, card.Id, cancellationToken).ConfigureAwait(false);
            row.AppointmentId = appointment.Id;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            // The client is named only here, where the code was right a moment ago: this is what may sign them in (ADR 0102),
            // and only on a card the code proved (ADR 0149): an emailed code does not open a card found by its number alone.
            return new PublicBookingVerification(PublicBookingVerificationOutcome.Booked, appointment.Id, ServiceId: row.ServiceId, ClientId: card.Proven ? appointment.ClientId : null) { Deposit = deposit };
        }
        catch (ClientAlreadyBookedException)
        {
            logger.LogInformation("Verification {VerificationId} passed but the client already has a visit at that time", row.Id);
            return new PublicBookingVerification(PublicBookingVerificationOutcome.AlreadyBooked, ServiceId: row.ServiceId);
        }
        catch (TooManyUpcomingVisitsException)
        {
            return new PublicBookingVerification(PublicBookingVerificationOutcome.TooManyUpcoming, ServiceId: row.ServiceId);
        }
        catch (NoLongerBookableException ex)
        {
            logger.LogInformation(ex, "Verification {VerificationId} passed but the service or the person was switched off", row.Id);
            return new PublicBookingVerification(PublicBookingVerificationOutcome.NoLongerBookable, ServiceId: row.ServiceId);
        }
        catch (SlotNoLongerAvailableException ex)
        {
            logger.LogInformation(ex, "Verification {VerificationId} passed but the slot was gone", row.Id);
            return new PublicBookingVerification(PublicBookingVerificationOutcome.SlotTaken, ServiceId: row.ServiceId);
        }
    }

    public Task<PublicAppointment?> FindAsync(Guid appointmentId, CancellationToken cancellationToken = default)
        => ProjectAsync(db.Appointments.Where(a => a.Id == appointmentId && a.Source == AppointmentSource.Online && a.PublicToken != null), cancellationToken);

    public Task<PublicAppointment?> FindByTokenAsync(string? publicToken, CancellationToken cancellationToken = default)
        => PublicBookingToken.LooksValid(publicToken)
            ? ProjectAsync(db.Appointments.Where(a => a.PublicToken == publicToken), cancellationToken)
            : Task.FromResult<PublicAppointment?>(null);

    public Task<PublicCancellation> CancelByTokenAsync(string? publicToken, CancellationToken cancellationToken = default)
        => VisitLock.InTransactionAsync(db, () => CancelByTokenLockedAsync(publicToken, cancellationToken), cancellationToken);

    private async Task<PublicCancellation> CancelByTokenLockedAsync(string? publicToken, CancellationToken cancellationToken)
    {
        await HoldVisitAsync(publicToken, cancellationToken).ConfigureAwait(false);
        var appointment = await FindByTokenAsync(publicToken, cancellationToken).ConfigureAwait(false);
        if (appointment is null)
        {
            return new PublicCancellation(PublicCancellationOutcome.NotFound);
        }

        if (!appointment.IsActive)
        {
            return new PublicCancellation(PublicCancellationOutcome.AlreadyCancelled, appointment);
        }

        if (appointment.Start <= clock.GetCurrentInstant())
        {
            return new PublicCancellation(PublicCancellationOutcome.TooLate, appointment);
        }

        // A visit of several services is cancelled whole (ADR 0095): the link stands for the visit, not for one part of it.
        var cancelled = await booking.CancelAsync(appointment.Id, byClient: true, reason: null, cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var otherId in await OtherActiveOfVisitAsync(appointment.Id, cancellationToken).ConfigureAwait(false))
        {
            await booking.CancelAsync(otherId, byClient: true, reason: null, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return new PublicCancellation(PublicCancellationOutcome.Cancelled, appointment with { Status = cancelled.Status });
    }

    public async Task<PublicReschedule> RescheduleByTokenAsync(string? publicToken, Guid? staffMemberId, Instant newStart, CancellationToken cancellationToken = default)
    {
        var appointment = await FindByTokenAsync(publicToken, cancellationToken).ConfigureAwait(false);
        if (appointment is null)
        {
            return new PublicReschedule(PublicRescheduleOutcome.NotFound);
        }

        if (!appointment.IsActive)
        {
            return new PublicReschedule(PublicRescheduleOutcome.NotActive, appointment);
        }

        var now = clock.GetCurrentInstant();
        // A visit of several services cannot be moved online yet (ADR 0095): the salon is asked, as inside the notice period.
        if (appointment.Start <= now || appointment.ServiceCount > 1)
        {
            return new PublicReschedule(PublicRescheduleOutcome.TooLate, appointment);
        }

        // The time it already has (a double submit, or the back button): nothing to do, and no second SMS.
        if (newStart == appointment.Start && (staffMemberId is null || staffMemberId == appointment.StaffMemberId))
        {
            return new PublicReschedule(PublicRescheduleOutcome.Moved, appointment);
        }

        // Inside the notice period of the salon's cancellation policy (ADR 0022) the salon is asked instead.
        var policy = await settings.LoadAsync<CancellationPolicySettings>(cancellationToken).ConfigureAwait(false);
        if (CancellationPolicy.IsInsideNotice(appointment.Start, now, policy.FreeChangeHours))
        {
            return new PublicReschedule(PublicRescheduleOutcome.TooLate, appointment);
        }

        try
        {
            var staff = staffMemberId;
            if (staff is null)
            {
                var zone = await ZoneAsync(cancellationToken).ConfigureAwait(false);
                var day = newStart.InZone(zone).Date;
                var slots = await availability.GetSlotsAsync(appointment.ServiceId, null, day, day, appointment.Id, SlotRule.Bookable, GapAudience.Online, cancellationToken).ConfigureAwait(false);
                staff = slots.FirstOrDefault(s => s.Start == newStart)?.StaffMemberId ?? throw new SlotNoLongerAvailableException();
            }

            await booking.MoveAsync(appointment.Id, staff.Value, newStart, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (ClientAlreadyBookedException)
        {
            logger.LogInformation("Reschedule of appointment {AppointmentId} refused: the client has another visit at that time", appointment.Id);
            return new PublicReschedule(PublicRescheduleOutcome.AlreadyBooked, appointment);
        }
        catch (AppointmentNotActiveException)
        {
            // Cancelled or finished on another screen in the same instant (ADR 0165).
            return new PublicReschedule(PublicRescheduleOutcome.NotActive, await FindByTokenAsync(publicToken, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is SlotNoLongerAvailableException or InvalidOperationException)
        {
            // Taken meanwhile, or the person stopped being bookable for this service: the client picks again.
            logger.LogInformation("Reschedule of appointment {AppointmentId} refused: {Reason}", appointment.Id, ex.GetType().Name);
            return new PublicReschedule(PublicRescheduleOutcome.SlotTaken, appointment);
        }

        return new PublicReschedule(PublicRescheduleOutcome.Moved, await FindByTokenAsync(publicToken, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Finds or creates the client by phone, picks the person for "anyone", books as Online. Throws <see cref="SlotNoLongerAvailableException"/>.</summary>
    private async Task<Appointment> BookPendingAsync(PhoneVerification pending, CancellationToken cancellationToken)
        => await BookPendingAsync(pending, (await cards.FindOrCreateAsync(pending, cancellationToken).ConfigureAwait(false)).Id, cancellationToken).ConfigureAwait(false);

    /// <summary>Books what the row carries for a client who is already known: the signed-in one (ADR 0102), or the one just found or created.</summary>
    private async Task<Appointment> BookPendingAsync(PhoneVerification pending, Guid clientId, CancellationToken cancellationToken)
    {
        await RefuseTooManyUpcomingAsync(clientId, cancellationToken).ConfigureAwait(false);

        // The services in order (ADR 0095): one for most bookings; for several the first appointment stands for the visit.
        // Each with the person the client chose for it, or nobody for "anyone" (ADR 0096): those are settled now, by
        // the plan the times came from.
        var parts = PartsOf(pending);
        List<Guid> staffIds;
        if (parts.All(p => p.StaffMemberId is not null))
        {
            staffIds = [.. parts.Select(p => p.StaffMemberId!.Value)];
        }
        else
        {
            staffIds = [.. (await PlanAsync(parts, pending.Start, cancellationToken).ConfigureAwait(false) ?? throw new SlotNoLongerAvailableException()).StaffMemberIds];
        }

        var booked = await booking.BookVisitAsync(
            new BookVisitRequest(clientId, staffIds[0], [.. parts.Select(p => p.ServiceId)], pending.Start, AppointmentSource.Online) { StaffMemberIds = staffIds },
            cancellationToken).ConfigureAwait(false);
        return booked[0];
    }

    /// <summary>The services of a pending booking in order, each with the person chosen for it, or nobody for "anyone".</summary>
    private static List<VisitPart> PartsOf(PhoneVerification pending)
        => [new VisitPart(PhoneVerificationRules.ServiceOf(pending), pending.StaffMemberId),
            .. pending.ExtraServiceIds.Select((id, i) => new VisitPart(id, i < pending.ExtraStaffIds.Count && pending.ExtraStaffIds[i] != Guid.Empty ? pending.ExtraStaffIds[i] : null))];

    /// <summary>
    /// Whether this client is asked for another deposit than the page showed (ADR 0170). Not said of a card that was only
    /// found by its number: whoever typed it has not proven that it is theirs.
    /// </summary>
    private async Task<DepositChange> DepositChangeAsync(PhoneVerification pending, Guid clientId, bool proven, CancellationToken cancellationToken)
        => proven ? await deposits.CompareAsync(PartsOf(pending), clientId, cancellationToken).ConfigureAwait(false) : DepositChange.None;

    /// <summary>
    /// Whether the client can confirm this visit signed in: a sign-in started now would stand (if not, they would be asked
    /// for a code again and again), and the visit can still be had. If it cannot, booking it says why.
    /// </summary>
    private async Task<bool> CanConfirmAsync(PhoneVerification pending, Guid clientId, CancellationToken cancellationToken)
        => await portal.FindClientAsync(clientId, clock.GetCurrentInstant(), cancellationToken).ConfigureAwait(false) is not null
            && await PlanAsync(PartsOf(pending), pending.Start, cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>The visit at that very time with a person for each part; null when it cannot be had.</summary>
    private async Task<VisitSlot?> PlanAsync(IReadOnlyList<VisitPart> parts, Instant start, CancellationToken cancellationToken)
    {
        var zone = await ZoneAsync(cancellationToken).ConfigureAwait(false);
        var day = start.InZone(zone).Date;
        var plan = await availability.GetVisitPlanAsync(parts, day, day, SlotRule.Bookable, GapAudience.Online, cancellationToken).ConfigureAwait(false);
        return plan.FirstOrDefault(s => s.Start == start);
    }

    /// <summary>
    /// Until a new client's first visit has been, they hold only so many upcoming ones booked online (ADR 0149). A visit
    /// of several services counts once. A visit has "been" when its time has passed and nobody cancelled it or marked it
    /// a no-show: salons do not always mark a visit as completed.
    /// </summary>
    private async Task RefuseTooManyUpcomingAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var limit = (await settings.LoadAsync<BookingSettings>(cancellationToken).ConfigureAwait(false)).NewClientMaxUpcoming;
        if (limit <= 0)
        {
            return;
        }

        var now = clock.GetCurrentInstant();
        var active = AppointmentStateMachine.Active.ToArray();
        var visits = db.Appointments.AsNoTracking().Where(a => a.ClientId == clientId);
        if (await visits.AnyAsync(a => a.Status == AppointmentStatus.Completed || (a.End <= now && active.Contains(a.Status)), cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var upcoming = await visits
            .Where(a => a.Source == AppointmentSource.Online && a.Start > now && active.Contains(a.Status))
            .Select(a => a.VisitGroupId ?? a.Id)
            .Distinct()
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);
        if (upcoming >= limit)
        {
            logger.LogInformation("Online booking refused: new client {ClientId} already holds {Count} upcoming visits", clientId, upcoming);
            throw new TooManyUpcomingVisitsException();
        }
    }

    /// <summary>
    /// Holds every part of the visit the link stands for (ADR 0165), always in the order of their ids: two links to one
    /// visit never wait for each other. What is read after is the visit as it is.
    /// </summary>
    private async Task HoldVisitAsync(string? publicToken, CancellationToken cancellationToken)
    {
        if (!PublicBookingToken.LooksValid(publicToken))
        {
            return;
        }

        var parts = await db.Appointments.AsNoTracking()
            .Where(a => a.PublicToken == publicToken || (a.VisitGroupId != null && db.Appointments.Any(b => b.PublicToken == publicToken && b.VisitGroupId == a.VisitGroupId)))
            .OrderBy(a => a.Id)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var id in parts)
        {
            await VisitLock.HoldAsync(db, id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The other appointments of the same visit that are still active; none for an appointment booked alone.</summary>
    private async Task<IReadOnlyList<Guid>> OtherActiveOfVisitAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        var groupId = await db.Appointments.AsNoTracking().Where(a => a.Id == appointmentId).Select(a => a.VisitGroupId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (groupId is null)
        {
            return [];
        }

        var active = AppointmentStateMachine.Active.ToArray();
        return await db.Appointments.AsNoTracking()
            .Where(a => a.VisitGroupId == groupId && a.Id != appointmentId && active.Contains(a.Status))
            .OrderBy(a => a.Start)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The number and the address were both proven by the same person (ADR 0153): a card without an address gets it, so the
    /// next booking needs no text. An address already on the card, or on another card, is left as it is.
    /// </summary>
    private async Task KeepProvenEmailAsync(Guid clientId, string email, CancellationToken cancellationToken)
    {
        var card = await db.Clients.FirstAsync(c => c.Id == clientId, cancellationToken).ConfigureAwait(false);
        if (card.Email is null && !await db.Clients.AnyAsync(c => c.Email == email, cancellationToken).ConfigureAwait(false))
        {
            card.Email = email;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<PublicAppointment?> ProjectAsync(IQueryable<Appointment> query, CancellationToken cancellationToken)
    {
        var row = await query.AsNoTracking()
            .Select(a => new
            {
                a.Id,
                a.ServiceId,
                a.StaffMemberId,
                a.Start,
                a.End,
                a.PriceAmount,
                a.Currency,
                a.DepositAmount,
                a.Status,
                a.PublicToken,
                a.VisitGroupId,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row?.PublicToken is null)
        {
            return null;
        }

        var serviceName = await db.Services.AsNoTracking().Where(s => s.Id == row.ServiceId).Select(s => s.Name).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? string.Empty;
        var staffName = await db.StaffMembers.AsNoTracking().Where(s => s.Id == row.StaffMemberId).Select(s => s.DisplayName).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? string.Empty;
        var single = new PublicAppointment(row.Id, row.ServiceId, serviceName, row.StaffMemberId, staffName, row.Start, row.End, new Money(row.PriceAmount, row.Currency), row.Status, row.PublicToken, row.DepositAmount > 0m ? new Money(row.DepositAmount, row.Currency) : null);
        if (row.VisitGroupId is not { } groupId)
        {
            return single;
        }

        // One visit of several services (ADR 0095) reads as one booking: every service named, from the first start to the
        // last end, the prices and deposits together. While the visit stands only its active parts count, so a part the
        // salon took out is not promised; a cancelled visit shows all it was.
        var parts = await db.Appointments.AsNoTracking()
            .Where(a => a.VisitGroupId == groupId)
            .OrderBy(a => a.Start)
            .Select(a => new { a.ServiceId, a.Start, a.End, a.PriceAmount, a.DepositAmount, a.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (single.IsActive)
        {
            parts = parts.Where(p => AppointmentStateMachine.IsActive(p.Status)).ToList();
        }

        if (parts.Count < 2)
        {
            return single;
        }

        var partIds = parts.Select(p => p.ServiceId).ToList();
        var names = await db.Services.AsNoTracking().Where(s => partIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken).ConfigureAwait(false);
        var deposit = parts.Sum(p => p.DepositAmount);
        return single with
        {
            ServiceName = VisitRules.JoinNames(parts.Select(p => names.GetValueOrDefault(p.ServiceId, string.Empty))),
            Start = parts[0].Start,
            End = parts[^1].End,
            Price = new Money(parts.Sum(p => p.PriceAmount), row.Currency),
            Deposit = deposit > 0m ? new Money(deposit, row.Currency) : null,
            ServiceCount = parts.Count,
        };
    }

    private async Task RequireActiveServicesAsync(IReadOnlyList<Guid> serviceIds, CancellationToken cancellationToken)
    {
        if (serviceIds.Count > VisitRules.MaxServices || serviceIds.Distinct().Count() != serviceIds.Count)
        {
            throw new ArgumentException($"A visit has one to {VisitRules.MaxServices} services, each once.", nameof(serviceIds));
        }

        if (await SwitchedOffServiceAsync(serviceIds, cancellationToken).ConfigureAwait(false) is { } gone)
        {
            throw new NoLongerBookableException($"Service {gone} does not exist or is not active in this salon.");
        }
    }

    /// <summary>The first of these services this salon does not offer (any more); null when all can be booked.</summary>
    private async Task<Guid?> SwitchedOffServiceAsync(IReadOnlyList<Guid> serviceIds, CancellationToken cancellationToken)
    {
        var activeIds = await db.Services.Where(s => serviceIds.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return serviceIds.Where(id => !activeIds.Contains(id)).Select(id => (Guid?)id).FirstOrDefault();
    }

    /// <summary>The booking as a row; stored only when a code is sent for it.</summary>
    private static PhoneVerification Pending(
        Guid tenantId,
        string phone,
        string firstName,
        string lastName,
        string? email,
        bool marketingConsent,
        string? wording,
        Guid serviceId,
        Guid? staffMemberId,
        Instant start,
        IReadOnlyList<Guid>? extraServiceIds,
        IReadOnlyList<Guid?>? extraStaffIds) => new()
        {
            TenantId = tenantId,
            PhoneE164 = phone,
            CodeSalt = string.Empty,
            CodeHash = string.Empty,
            ServiceId = serviceId,
            ExtraServiceIds = [.. extraServiceIds ?? []],
            ExtraStaffIds = [.. (extraServiceIds ?? []).Select((_, i) => extraStaffIds is { } people && i < people.Count ? people[i] ?? Guid.Empty : Guid.Empty)],
            StaffMemberId = staffMemberId,
            Start = start,
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            MarketingConsent = marketingConsent,
            ConsentWording = wording,
        };

    private async Task<TenantInfo> RequireTenantAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new TenantViolationException("Online booking is per salon, but no tenant is set in the current scope.");
        return await tenantLookup.FindByIdAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist.");
    }

    private async Task<DateTimeZone> ZoneAsync(CancellationToken cancellationToken)
    {
        var tenant = await RequireTenantAsync(cancellationToken).ConfigureAwait(false);
        return DateTimeZoneProviders.Tzdb.GetZoneOrNull(tenant.TimeZoneId) ?? DateTimeZone.Utc;
    }

    private static string RequireWording(string? wording)
    {
        if (string.IsNullOrWhiteSpace(wording))
        {
            throw new ArgumentException("Marketing consent needs the wording the client agreed to.", nameof(wording));
        }

        var trimmed = wording.Trim();
        return trimmed.Length <= Client.MarketingConsentWordingMaxLength
            ? trimmed
            : throw new ArgumentException($"Consent wording can have at most {Client.MarketingConsentWordingMaxLength} characters.", nameof(wording));
    }
}