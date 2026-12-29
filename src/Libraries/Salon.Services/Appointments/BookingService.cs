using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;
using Salon.Core.Appointments;
using Salon.Core.Appointments.Events;
using Salon.Core.Booking;
using Salon.Core.Catalog;
using Salon.Core.Events;
using Salon.Core.Payments;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Availability;
using Salon.Services.Catalog;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Services.Tenancy;

namespace Salon.Services.Appointments;

internal sealed class BookingService(
    SalonDbContext db,
    ITenantContext tenantContext,
    ITenantLookup tenantLookup,
    IAvailabilityService availability,
    IServiceOfferingResolver offerings,
    IDepositTermsService deposits,
    ISettingService settings,
    IEventPublisher publisher,
    IClock clock) : IBookingService
{
    public async Task<Appointment> BookAsync(BookAppointmentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var booked = await BookVisitAsync(
            new BookVisitRequest(request.ClientId, request.StaffMemberId, [request.ServiceId], request.Start, request.Source, request.Notes, request.ByUserId),
            cancellationToken).ConfigureAwait(false);
        return booked[0];
    }

    public async Task<IReadOnlyList<Appointment>> BookVisitAsync(BookVisitRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Notes?.Length > Appointment.NotesMaxLength)
        {
            throw new ArgumentException($"Notes may have at most {Appointment.NotesMaxLength} characters.", nameof(request));
        }

        if (request.ServiceIds.Count is 0 or > VisitRules.MaxServices || request.ServiceIds.Distinct().Count() != request.ServiceIds.Count)
        {
            throw new ArgumentException($"A visit has one to {VisitRules.MaxServices} services, each once.", nameof(request));
        }

        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var found = await db.Services.AsNoTracking()
            .Where(s => request.ServiceIds.Contains(s.Id) && s.IsActive)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var services = request.ServiceIds
            .Select(id => found.FirstOrDefault(s => s.Id == id) ?? throw new NoLongerBookableException($"Service {id} does not exist or is not active in this salon."))
            .ToList();
        // Who does each part (ADR 0096): one person for all of it unless the request names a person for every part.
        var staffIds = request.StaffMemberIds is { Count: > 0 } named ? named : [.. request.ServiceIds.Select(_ => request.StaffMemberId)];
        if (staffIds.Count != request.ServiceIds.Count)
        {
            throw new ArgumentException("A visit names a person for every one of its services, or one for all.", nameof(request));
        }

        var distinctStaff = staffIds.Distinct().ToList();
        var bookable = await db.StaffMembers
            .Where(s => distinctStaff.Contains(s.Id) && s.IsActive && s.IsBookable)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (distinctStaff.FirstOrDefault(id => !bookable.Contains(id)) is { } gone && gone != Guid.Empty)
        {
            throw new NoLongerBookableException($"Staff member {gone} does not exist or is not bookable in this salon.");
        }

        // This person's own duration and price, or the service's (ADR 0018); someone who does not offer it cannot be booked.
        var offered = new List<ServiceOffering>();
        for (var i = 0; i < services.Count; i++)
        {
            var offering = await offerings.ResolveAsync(services[i].Id, staffIds[i], cancellationToken).ConfigureAwait(false);
            if (!offering.Offers)
            {
                throw new NoLongerBookableException($"Staff member {staffIds[i]} does not offer service {services[i].Id}.");
            }

            offered.Add(offering);
        }

        var day = request.Start.InZone(zone).Date;
        RefuseTooFarAhead(day, zone, AudienceOf(request.Source));

        // The same rules the client saw: working hours, other bookings, notice and advance limit, as of now. For several
        // services the whole visit has to fit, one service after another, each with its own person (ADR 0095, ADR 0096).
        // A start on the grid or one a client may have been offered (ADR 0111) is accepted.
        var plan = await availability.GetVisitPlanAsync([.. services.Select((s, i) => new VisitPart(s.Id, staffIds[i]))], day, day, SlotRule.Bookable, AudienceOf(request.Source), cancellationToken).ConfigureAwait(false);
        if (!plan.Any(s => s.Start == request.Start))
        {
            throw new SlotNoLongerAvailableException();
        }

        // The client is in the salon for the whole visit (ADR 0135): online they cannot book a second visit over one they
        // already have. The desk may, and is told after.
        if (request.Source == AppointmentSource.Online)
        {
            var visitEnd = request.Start.Plus(offered.Aggregate(Duration.Zero, (sum, o) => sum + o.Duration));
            await RefuseClientOverlapAsync(request.ClientId, request.Start, visitEnd, null, null, cancellationToken).ConfigureAwait(false);
        }

        // The deposit this booking asks for (ADR 0023): the client's own rule, else the service's, else the salon's.
        var depositTerms = await deposits.ForAsync(request.ClientId, cancellationToken).ConfigureAwait(false);

        var now = clock.GetCurrentInstant();
        Guid? visitGroupId = services.Count > 1 ? Guid.CreateVersion7() : null;
        var appointments = new List<Appointment>();
        var start = request.Start;
        for (var i = 0; i < services.Count; i++)
        {
            var service = services[i];
            var offering = offered[i];
            // The processing gap of this visit (ADR 0135): the service's window inside the duration this booking
            // actually takes. A person's own shorter duration fails closed: the visit is one solid block.
            var (gapStart, gapEnd) = AppointmentGapRules.ForVisit(start, offering.Duration, service.ProcessingMinutes, service.ProcessingStartsAfterMinutes);
            var appointment = new Appointment
            {
                TenantId = tenantContext.TenantId!.Value,
                ClientId = request.ClientId,
                StaffMemberId = staffIds[i],
                ServiceId = service.Id,
                Start = start,
                End = start.Plus(offering.Duration),
                GapStart = gapStart,
                GapEnd = gapEnd,
                // Every booking gets the secret of the client's own link (ADR 0014, ADR 0029), so a visit booked at the desk can be
                // confirmed, changed and cancelled by the client like one booked online.
                PublicToken = PublicBookingToken.Generate(),
                VisitGroupId = visitGroupId,
                Status = AppointmentStatus.Booked,
                Source = request.Source,
                Notes = request.Notes,
                PriceAmount = offering.Price,
                DepositAmount = depositTerms.Amount(offering.Price, service.DepositPercent),
                Currency = service.Currency,
                DurationMinutes = (int)offering.Duration.TotalMinutes,
                CreatedAt = now,
                CreatedByUserId = request.ByUserId,
            };
            db.Appointments.Add(appointment);
            db.AppointmentStatusChanges.Add(new AppointmentStatusChange
            {
                TenantId = appointment.TenantId,
                AppointmentId = appointment.Id,
                From = null,
                To = AppointmentStatus.Booked,
                At = now,
                ByUserId = request.ByUserId,
            });
            appointments.Add(appointment);
            start = appointment.End;
        }

        try
        {
            // The publisher's SaveChangesAsync flushes the appointments, their status changes and the outbox rows together
            // (ADR 0007), so even outside a command transaction they commit as one, and the exclusion constraint fires
            // here: the first publish writes every appointment of the visit, so it is booked whole or not at all.
            foreach (var appointment in appointments)
            {
                await publisher.PublishAsync(
                    new AppointmentBooked(appointment.Id, appointment.TenantId, appointment.ClientId, appointment.StaffMemberId, appointment.ServiceId, appointment.Start, appointment.End, appointment.Source),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            // Another booking of the same person won the race between our slot check and the insert. Forget the rows we
            // added (appointments, status changes, outbox messages) so the scope stays usable for a fresh slot list.
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
            {
                entry.State = EntityState.Detached;
            }

            throw new SlotNoLongerAvailableException("The chosen time has just been taken; please pick another slot.", ex);
        }

        return appointments;
    }

    public Task<Appointment> ConfirmAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default)
        => TransitionAsync(appointmentId, AppointmentStatus.Confirmed, byUserId, null, (a, at) => new AppointmentConfirmed(a.Id, a.TenantId, at), cancellationToken);

    public Task<Appointment> MarkArrivedAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default)
        => TransitionAsync(appointmentId, AppointmentStatus.Arrived, byUserId, null, (a, at) => new AppointmentArrived(a.Id, a.TenantId, at), cancellationToken);

    public Task<Appointment> CompleteAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default)
        => TransitionAsync(
            appointmentId,
            AppointmentStatus.Completed,
            byUserId,
            null,
            (a, at) => new AppointmentCompleted(a.Id, a.TenantId, at),
            cancellationToken,
            KeepCommissionRatesAsync);

    /// <summary>
    /// Who is booking decides whether a visit's processing gap counts as free (ADR 0135): the salon's own people and its
    /// imported diary may drop a booking into the gap whatever the setting says, a client on the public page only when
    /// the salon has switched <see cref="BookingSettings.OnlineBookingInGaps"/> on. The source is the booking's own record of
    /// who made it, set by server code at every entry point, so no caller can forget to say.
    /// </summary>
    private static GapAudience AudienceOf(AppointmentSource source)
        => source == AppointmentSource.Online ? GapAudience.Online : GapAudience.Desk;

    /// <summary>A day past the desk's year is refused in its own words (ADR 0171): "just been taken" would send the desk looking for another time that day.</summary>
    private void RefuseTooFarAhead(LocalDate day, DateTimeZone zone, GapAudience audience)
    {
        var lastDay = BookingSettings.LastDeskDay(clock.GetCurrentInstant().InZone(zone).Date);
        if (audience == GapAudience.Desk && day > lastDay)
        {
            throw new TooFarAheadException(lastDay);
        }
    }

    /// <summary>
    /// The person's commission rates of today go with the visit, so a later raise does not rewrite this month
    /// (ADR 0059). Set before the event is published, whose save writes the visit.
    /// </summary>
    private async Task KeepCommissionRatesAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        var rates = await db.StaffMembers.AsNoTracking()
            .Where(s => s.Id == appointment.StaffMemberId)
            .Select(s => new { s.ServiceCommissionPercent, s.ProductCommissionPercent })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        appointment.CommissionRatesKept = true;
        appointment.ServiceCommissionPercent = rates?.ServiceCommissionPercent;
        appointment.ProductCommissionPercent = rates?.ProductCommissionPercent;
    }

    public Task<Appointment> MarkNoShowAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default)
        => TransitionAsync(appointmentId, AppointmentStatus.NoShow, byUserId, null, (a, at) => new AppointmentNoShow(a.Id, a.TenantId, at), cancellationToken);

    public Task<Appointment> UndoNoShowAsync(Guid appointmentId, Guid? byUserId = null, CancellationToken cancellationToken = default)
        => VisitLock.InTransactionAsync(db, () => UndoNoShowLockedAsync(appointmentId, byUserId, cancellationToken), cancellationToken);

    private async Task<Appointment> UndoNoShowLockedAsync(Guid appointmentId, Guid? byUserId, CancellationToken cancellationToken)
    {
        var appointment = await LockedAsync(appointmentId, cancellationToken).ConfigureAwait(false);
        var history = await db.AppointmentStatusChanges.AsNoTracking()
            .Where(c => c.AppointmentId == appointmentId && c.To == AppointmentStatus.NoShow)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var marking = NoShowUndoRules.Marking(history)
            ?? throw new InvalidAppointmentTransitionException($"The history of appointment {appointmentId} does not say what it was before the no-show.");
        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        db.AppointmentStatusChanges.Add(AppointmentStateMachine.UndoNoShow(appointment, marking, now, zone, byUserId));
        try
        {
            // The visit holds its time again, so the exclusion constraint decides here whether it still can.
            await publisher.PublishAsync(new AppointmentNoShowUndone(appointment.Id, appointment.TenantId, now, appointment.Status), cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            // Put the appointment back as loaded and forget the rows we added, so the scope stays usable.
            var entry = db.Entry(appointment);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            entry.State = EntityState.Unchanged;
            foreach (var added in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
            {
                added.State = EntityState.Detached;
            }

            throw new SlotNoLongerAvailableException("The time of the visit has been booked since.", ex);
        }

        return appointment;
    }

    public Task<Appointment> CancelAsync(Guid appointmentId, bool byClient, string? reason, Guid? byUserId = null, CancellationToken cancellationToken = default)
    {
        if (reason?.Length > Appointment.CancellationReasonMaxLength)
        {
            throw new ArgumentException($"A cancellation reason may have at most {Appointment.CancellationReasonMaxLength} characters.", nameof(reason));
        }

        var to = byClient ? AppointmentStatus.CancelledByClient : AppointmentStatus.CancelledBySalon;
        return TransitionAsync(appointmentId, to, byUserId, reason, (a, at) => new AppointmentCancelled(a.Id, a.TenantId, at, a.Status), cancellationToken, KeepWhetherLateAsync);
    }

    /// <summary>
    /// Whether this was a late cancellation goes with the visit, by the policy of now (ADR 0173). A visit of several
    /// services is judged by where it begins: the parts the salon took out earlier do not count.
    /// </summary>
    private async Task KeepWhetherLateAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        if (appointment.Status == AppointmentStatus.CancelledBySalon)
        {
            // Only a client can be late: when the salon cancels, all of the money is theirs and there is no fee.
            appointment.CancelledLate = false;
            return;
        }

        var start = appointment.Start;
        if (appointment.VisitGroupId is { } groupId)
        {
            AppointmentStatus[] ofTheVisit = [.. AppointmentStateMachine.Active, AppointmentStatus.CancelledByClient];
            var first = await db.Appointments
                .Where(a => a.VisitGroupId == groupId && ofTheVisit.Contains(a.Status))
                .MinAsync(a => (Instant?)a.Start, cancellationToken).ConfigureAwait(false);
            start = first is { } begins && begins < start ? begins : start;
        }

        var policy = await settings.LoadAsync<CancellationPolicySettings>(cancellationToken).ConfigureAwait(false);
        var at = appointment.CancelledAt ?? clock.GetCurrentInstant();

        // A client who phones after the visit began is late even when the salon sets no free period: it ends at the start.
        appointment.CancelledLate = at > start || CancellationPolicy.IsInsideNotice(start, at, policy.FreeChangeHours);
    }

    public Task<Appointment> MoveAsync(Guid appointmentId, Guid staffMemberId, Instant newStart, Guid? byUserId = null, GapAudience audience = GapAudience.Online, CancellationToken cancellationToken = default)
        => VisitLock.InTransactionAsync(db, () => MoveLockedAsync(appointmentId, staffMemberId, newStart, byUserId, audience, cancellationToken), cancellationToken);

    private async Task<Appointment> MoveLockedAsync(Guid appointmentId, Guid staffMemberId, Instant newStart, Guid? byUserId, GapAudience audience, CancellationToken cancellationToken)
    {
        var appointment = await LockedAsync(appointmentId, cancellationToken).ConfigureAwait(false);
        if (!AppointmentStateMachine.IsActive(appointment.Status))
        {
            throw new AppointmentNotActiveException(appointmentId, appointment.Status);
        }

        var staffExists = await db.StaffMembers
            .AnyAsync(s => s.Id == staffMemberId && s.IsActive && s.IsBookable, cancellationToken)
            .ConfigureAwait(false);
        if (!staffExists)
        {
            throw new InvalidOperationException($"Staff member {staffMemberId} does not exist or is not bookable in this salon.");
        }

        // The same rules as a new booking, except that the time this visit holds now is free for it.
        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var day = newStart.InZone(zone).Date;
        RefuseTooFarAhead(day, zone, audience);
        var slots = await availability.GetSlotsAsync(appointment.ServiceId, staffMemberId, day, day, appointment.Id, SlotRule.Bookable, audience, cancellationToken).ConfigureAwait(false);
        if (!slots.Any(s => s.Start == newStart))
        {
            throw new SlotNoLongerAvailableException();
        }

        // The slot list measures the service; the visit keeps its own length and gap, which differ once its gap was
        // stretched (ADR 0135 step 5) or when the new person's own duration is not the one booked. What is written must fit.
        var ownGap = ProcessingGap.Of(appointment);
        if (!await availability.CanHoldAsync(staffMemberId, newStart, Duration.FromMinutes(appointment.DurationMinutes), ownGap, appointment.Id, audience, cancellationToken).ConfigureAwait(false))
        {
            throw new SlotNoLongerAvailableException();
        }

        // The client moving their own visit cannot land it on another of theirs (ADR 0135); the visit itself and the
        // other parts of it do not count. The desk is not refused for that.
        if (audience == GapAudience.Online)
        {
            var newEnd = newStart.Plus(Duration.FromMinutes(appointment.DurationMinutes));
            await RefuseClientOverlapAsync(appointment.ClientId, newStart, newEnd, appointment.Id, appointment.VisitGroupId, cancellationToken).ConfigureAwait(false);
        }

        var now = clock.GetCurrentInstant();
        var oldStart = appointment.Start;
        var oldStaffMemberId = appointment.StaffMemberId;
        // The gap travels with the visit (ADR 0135): the same window, the same length, relative to the new start.
        (appointment.GapStart, appointment.GapEnd) = AppointmentGapRules.Shifted(appointment.GapStart, appointment.GapEnd, oldStart, newStart);
        appointment.Start = newStart;
        appointment.End = newStart.Plus(Duration.FromMinutes(appointment.DurationMinutes));
        appointment.StaffMemberId = staffMemberId;
        db.AppointmentStatusChanges.Add(new AppointmentStatusChange
        {
            TenantId = appointment.TenantId,
            AppointmentId = appointment.Id,
            From = appointment.Status,
            To = appointment.Status,
            At = now,
            ByUserId = byUserId,
            Reason = IBookingService.MoveReason,
            MovedFromStart = oldStart,
            MovedToStart = newStart,
            MovedFromStaffMemberId = oldStaffMemberId,
            MovedToStaffMemberId = staffMemberId,
        });
        try
        {
            await publisher.PublishAsync(
                new AppointmentMoved(appointment.Id, appointment.TenantId, oldStart, newStart, staffMemberId),
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            // Another booking of the new person won the race between the slot check and the update. Put the appointment back
            // as loaded and forget the rows we added, so the scope stays usable for a fresh slot list.
            var entry = db.Entry(appointment);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            entry.State = EntityState.Unchanged;
            foreach (var added in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
            {
                added.State = EntityState.Detached;
            }

            throw new SlotNoLongerAvailableException("The chosen time has just been taken; please pick another slot.", ex);
        }

        return appointment;
    }

    public Task<Appointment> ChangeGapAsync(Guid appointmentId, int gapMinutes, Guid? byUserId = null, CancellationToken cancellationToken = default)
    {
        if (!AppointmentGapRules.IsLengthAllowed(gapMinutes))
        {
            throw new ArgumentOutOfRangeException(nameof(gapMinutes), gapMinutes, $"A gap is {AppointmentGapRules.MinLengthMinutes} to {ServiceRules.MaxProcessingMinutes} minutes, in steps of {AppointmentGapRules.MinLengthMinutes}.");
        }

        return VisitLock.InTransactionAsync(db, () => ChangeGapLockedAsync(appointmentId, gapMinutes, byUserId, cancellationToken), cancellationToken);
    }

    private async Task<Appointment> ChangeGapLockedAsync(Guid appointmentId, int gapMinutes, Guid? byUserId, CancellationToken cancellationToken)
    {
        var appointment = await LockedAsync(appointmentId, cancellationToken).ConfigureAwait(false);
        if (!AppointmentStateMachine.IsActive(appointment.Status))
        {
            throw new AppointmentNotActiveException(appointmentId, appointment.Status);
        }

        var resized = AppointmentGapRules.Resized(appointment.End, appointment.GapStart, appointment.GapEnd, gapMinutes)
            ?? throw new InvalidOperationException($"Appointment {appointmentId} has no processing gap to change.");
        if (resized.GapEnd == appointment.GapEnd)
        {
            return appointment;
        }

        // Checked like a move (ADR 0135 step 5): the new second part must be clear of everything the person is busy with,
        // and the visit must still end inside their hours. The desk is doing it, so other visits' gaps are free.
        var duration = resized.End - appointment.Start;
        var shape = new ProcessingGap((int)(appointment.GapStart!.Value - appointment.Start).TotalMinutes, gapMinutes);
        if (!await availability.CanHoldAsync(appointment.StaffMemberId, appointment.Start, duration, shape, appointment.Id, GapAudience.Desk, cancellationToken).ConfigureAwait(false))
        {
            throw new SlotNoLongerAvailableException("The person is not free for the visit's new length.");
        }

        appointment.GapEnd = resized.GapEnd;
        appointment.End = resized.End;
        appointment.DurationMinutes = (int)duration.TotalMinutes;
        // History like a move (the status stays), with its own marker; no event: the client's time changes by minutes
        // while they are in the chair, and nobody is texted for it.
        db.AppointmentStatusChanges.Add(new AppointmentStatusChange
        {
            TenantId = appointment.TenantId,
            AppointmentId = appointment.Id,
            From = appointment.Status,
            To = appointment.Status,
            At = clock.GetCurrentInstant(),
            ByUserId = byUserId,
            Reason = AppointmentGapRules.ChangedReason,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            // Somebody booked the time between the check and the save: put the visit back as loaded.
            var entry = db.Entry(appointment);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            entry.State = EntityState.Unchanged;
            foreach (var added in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
            {
                added.State = EntityState.Detached;
            }

            throw new SlotNoLongerAvailableException("The time has just been taken; the gap was not changed.", ex);
        }

        return appointment;
    }

    public async Task<ClientOwnOverlap?> FindClientOverlapAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        var visit = await db.Appointments.AsNoTracking()
            .Where(a => a.Id == appointmentId)
            .Select(a => new { a.ClientId, a.Start, a.End, a.VisitGroupId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (visit is null)
        {
            return null;
        }

        return await (
                from a in ClientOverlaps(visit.ClientId, visit.Start, visit.End, appointmentId, visit.VisitGroupId)
                join s in db.Services on a.ServiceId equals s.Id
                join m in db.StaffMembers on a.StaffMemberId equals m.Id
                orderby a.Start, a.Id
                select new ClientOwnOverlap(a.Id, a.Start, a.End, s.Name, m.DisplayName))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Throws <see cref="ClientAlreadyBookedException"/> when the client has another active visit in [start, end).</summary>
    private async Task RefuseClientOverlapAsync(Guid clientId, Instant start, Instant end, Guid? exceptId, Guid? exceptVisitGroupId, CancellationToken cancellationToken)
    {
        if (await ClientOverlaps(clientId, start, end, exceptId, exceptVisitGroupId).AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ClientAlreadyBookedException();
        }
    }

    /// <summary>
    /// The client's active visits that overlap [start, end) by the client's own time, the whole visit, gaps included: the
    /// client waits in the chair while the colour develops. Half-open, so one ending as the other starts is fine.
    /// </summary>
    private IQueryable<Appointment> ClientOverlaps(Guid clientId, Instant start, Instant end, Guid? exceptId, Guid? exceptVisitGroupId)
    {
        var active = AppointmentStateMachine.Active.ToArray();
        return db.Appointments.AsNoTracking()
            .Where(a => a.ClientId == clientId && active.Contains(a.Status) && a.Start < end && a.End > start)
            .Where(a => exceptId == null || a.Id != exceptId)
            .Where(a => exceptVisitGroupId == null || a.VisitGroupId == null || a.VisitGroupId != exceptVisitGroupId);
    }

    public async Task<IReadOnlyList<Appointment>> GetDayAsync(LocalDate day, CancellationToken cancellationToken = default)
    {
        var zone = await TenantZone.ResolveAsync(tenantContext, tenantLookup, cancellationToken).ConfigureAwait(false);
        var dayStart = zone.AtStartOfDay(day).ToInstant();
        var dayEnd = zone.AtStartOfDay(day.PlusDays(1)).ToInstant();
        var active = AppointmentStateMachine.Active.ToArray();

        return await db.Appointments.AsNoTracking()
            .Where(a => active.Contains(a.Status) && a.Start >= dayStart && a.Start < dayEnd)
            .OrderBy(a => a.Start).ThenBy(a => a.StaffMemberId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The visit, held until the transaction ends (<see cref="VisitLock"/>) and read as it is now: whoever was changing
    /// it at this very moment has finished. A copy this scope read earlier is refreshed, for a query would hand it back
    /// as it was.
    /// </summary>
    private async Task<Appointment> LockedAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        if (await VisitLock.HoldAsync(db, appointmentId, cancellationToken).ConfigureAwait(false) == 0)
        {
            throw new AppointmentNotFoundException(appointmentId);
        }

        if (db.ChangeTracker.Entries<Appointment>().FirstOrDefault(e => e.Entity.Id == appointmentId) is not { } known)
        {
            return await db.Appointments.FirstAsync(a => a.Id == appointmentId, cancellationToken).ConfigureAwait(false);
        }

        await known.ReloadAsync(cancellationToken).ConfigureAwait(false);
        return known.Entity;
    }

    private Task<Appointment> TransitionAsync(
        Guid appointmentId,
        AppointmentStatus to,
        Guid? byUserId,
        string? reason,
        Func<Appointment, Instant, IEvent> eventFor,
        CancellationToken cancellationToken,
        Func<Appointment, CancellationToken, Task>? alsoChange = null)
        => VisitLock.InTransactionAsync(db, () => TransitionLockedAsync(appointmentId, to, byUserId, reason, eventFor, alsoChange, cancellationToken), cancellationToken);

    private async Task<Appointment> TransitionLockedAsync(
        Guid appointmentId,
        AppointmentStatus to,
        Guid? byUserId,
        string? reason,
        Func<Appointment, Instant, IEvent> eventFor,
        Func<Appointment, CancellationToken, Task>? alsoChange,
        CancellationToken cancellationToken)
    {
        var appointment = await LockedAsync(appointmentId, cancellationToken).ConfigureAwait(false);

        var now = clock.GetCurrentInstant();
        // Throws InvalidAppointmentTransitionException before anything is tracked as changed.
        var change = AppointmentStateMachine.Transition(appointment, to, now, byUserId, reason);
        db.AppointmentStatusChanges.Add(change);
        if (alsoChange is not null)
        {
            await alsoChange(appointment, cancellationToken).ConfigureAwait(false);
        }

        await publisher.PublishAsync(eventFor(appointment, now), cancellationToken).ConfigureAwait(false);
        return appointment;
    }
}