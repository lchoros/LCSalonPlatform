using Microsoft.EntityFrameworkCore;
using Salon.Core.Domain;
using Salon.Core.Events;
using Salon.Core.Messaging;
using Salon.Core.Payments;
using Salon.Core.Payments.Events;
using Salon.Data;
using Salon.Services.Formatting;
using Salon.Services.Payments;

namespace Salon.Services.Notifications;

/// <summary>
/// Tells the client by email what became of the money of a cancelled visit (ADR 0173): it was given back, or the salon
/// keeps it. Never by text. How much is read when the email is written: from the ledger's line, or from what is held.
/// </summary>
public sealed class MoneyBackEmailConsumer(SalonDbContext db, IMoneyBackService moneyBack, AppointmentMessageReader reader, AppointmentNotifier notifier)
    : IConsumer<VisitMoneyGivenBack>, IConsumer<VisitMoneyKept>
{
    public async Task HandleAsync(VisitMoneyGivenBack domainEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var line = await db.ClientAccountEntries.AsNoTracking()
            .Where(e => e.Id == domainEvent.EntryId)
            .Select(e => new { e.Amount, e.Currency })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (line is not null)
        {
            await SendAsync(MessageTemplateCatalog.MoneyBackGiven, domainEvent.AppointmentId, new Money(line.Amount, line.Currency), null, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task HandleAsync(VisitMoneyKept domainEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        // Given back after all, before this went out: the other email says so.
        var visit = (await moneyBack.GetForVisitAsync(domainEvent.AppointmentId, cancellationToken).ConfigureAwait(false)).Cancelled.FirstOrDefault(v => v.AppointmentId == domainEvent.AppointmentId);
        if (visit is { State: MoneyBackState.Kept })
        {
            await SendAsync(MessageTemplateCatalog.MoneyBackKept, visit.AppointmentId, visit.Held, visit.SalonNote ?? string.Empty, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SendAsync(string template, Guid appointmentId, Money amount, string? salonNote, CancellationToken cancellationToken)
    {
        if (await reader.ReadAsync(appointmentId, cancellationToken).ConfigureAwait(false) is not { } data)
        {
            return;
        }

        var tokens = MessageTokens.Empty
            .Add("SalonName", data.Tenant.Name)
            .Add("ClientFirstName", data.ClientFirstName)
            .Add("ServiceName", data.ServiceName)
            .Add("StaffName", data.StaffName)
            .Add("AppointmentStart", BookingSmsTokens.FormatStart(data.Start, data.Zone, data.Culture))
            .Add("Amount", amount.ToDisplayString(data.Culture));
        if (salonNote is not null)
        {
            tokens = tokens.Add(MessageTemplateCatalog.SalonNoteToken, salonNote);
        }

        await notifier.SendAsync(MessageChannel.Email, template, data, tokens, cancellationToken).ConfigureAwait(false);
    }
}