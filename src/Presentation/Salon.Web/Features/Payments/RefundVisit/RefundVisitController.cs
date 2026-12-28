using System.Globalization;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Services.Payments;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Payments.RefundVisit;

/// <summary>
/// Money the salon gave back for a visit that was paid (ADR 0168). A command: the line of money commits or nothing does.
/// </summary>
/// <param name="Amount">Above zero and no more than can still go back for the visit.</param>
/// <param name="RefundId">The id the form was given; the same form sent twice is one refund.</param>
public sealed record RefundVisitCommand(Guid AppointmentId, decimal Amount, PaymentChoice Method, string? Reason, Guid? RefundId, Guid? ByUserId) : ICommand<VisitBill>;

public sealed class RefundVisitValidator : AbstractValidator<RefundVisitCommand>
{
    public RefundVisitValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        // How much can go back only the account knows; it refuses anything above.
        RuleFor(c => c.Reason)
            .Cascade(CascadeMode.Stop)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage(_ => localizer["Payments.Fee.Refused.RefundReasonRequired"])
            .MaximumLength(ClientAccountEntry.NoteMaxLength)
            .WithMessage(_ => localizer.Format("Payments.Fee.Validation.ReasonTooLong", ClientAccountEntry.NoteMaxLength));
    }
}

/// <summary>Hands the refund to <see cref="IClientAccountService"/>, which owns the bill; nothing about money is decided in a slice.</summary>
public sealed class RefundVisitHandler(IClientAccountService account) : IRequestHandler<RefundVisitCommand, VisitBill>
{
    public Task<VisitBill> HandleAsync(RefundVisitCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return account.RefundVisitAsync(request.AppointmentId, request.Amount, request.Method, request.Reason, request.ByUserId, request.RefundId, cancellationToken);
    }
}

/// <summary>
/// <c>POST /admin/payments/checkout/{appointmentId}/refund</c> (ADR 0168). It only records what the salon handed back
/// itself. Tenant only, behind the checkout's own permissions (<see cref="Permissions.PaymentsRecord"/> and
/// <see cref="Permissions.ClientsView"/>), as a product or a deposit going back. Every answer is a redirect to the bill,
/// with what was recorded or with the reason nothing changed; another salon's id is a 404 like a missing one.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.PaymentsRecord)]
[RequirePermission(Permissions.ClientsView)]
[Route("admin/payments/checkout/{appointmentId:guid}/refund")]
public sealed class RefundVisitController(IDispatcher dispatcher, ILocalizationService localizer) : SalonControllerBase
{
    /// <summary>The bill of a visit; the Checkout slice owns the route.</summary>
    public const string CheckoutPath = "/admin/payments/checkout";

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Refund(Guid appointmentId, decimal? amount, PaymentChoice? method, string? reason, Guid? refund, CancellationToken cancellationToken)
    {
        // Letters where the amount goes, or no method: said our way, and nothing is recorded.
        if (!ModelState.IsValid || amount is not { } value || method is not { } chosen)
        {
            SetProblem(localizer["Payments.Checkout.Refund.Refused.Incomplete"]);
            return Redirect($"{CheckoutPath}/{appointmentId}");
        }

        try
        {
            var bill = await dispatcher.SendAsync(new RefundVisitCommand(appointmentId, value, chosen, reason, refund, CurrentUserId()), cancellationToken);
            SetFlash(localizer.Format("Payments.Checkout.Refund.Recorded", (bill.Price with { Amount = value }).ToDisplayString(CultureInfo.CurrentCulture)));
        }
        catch (ValidationException ex)
        {
            SetProblem(string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)));
        }
        catch (ClientAccountException ex) when (ex.Refusal == ClientAccountRefusal.NotFound)
        {
            return NotFound();
        }
        catch (ClientAccountException ex)
        {
            SetProblem(localizer[$"Payments.Fee.Refused.{ex.Refusal}"]);
        }

        return Redirect($"{CheckoutPath}/{appointmentId}");
    }

    private Guid? CurrentUserId() => Guid.TryParse(User.FindFirstValue(UserClaimTypes.Subject), out var id) ? id : null;
}