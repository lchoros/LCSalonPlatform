using NodaTime;
using Salon.Core.Cqrs;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// Makes the processing gap of one visit longer or shorter, from its card (ADR 0135 step 5): the colour needs longer to
/// develop, or less. <see cref="ChangeGapValidator"/> holds the input rule; the booking service checks the person is
/// free for the new length, moves the second part and the end with it and writes the history row.
/// </summary>
/// <param name="Minutes">The new length of the gap, one of <see cref="Core.Appointments.AppointmentGapRules.LengthChoices"/>.</param>
/// <param name="ByUserId">The signed-in user (the <c>sub</c> claim), recorded on the history row.</param>
public sealed record ChangeGapCommand(Guid AppointmentId, int? Minutes, Guid? ByUserId) : ICommand<ChangeGapResult>;

/// <param name="Day">The visit's day in the salon's time, for the redirect to the calendar.</param>
/// <param name="End">The visit's new end in the salon's time, for the confirmation.</param>
public sealed record ChangeGapResult(Guid AppointmentId, Guid StaffMemberId, string ClientName, LocalDate Day, int Minutes, LocalTime End);