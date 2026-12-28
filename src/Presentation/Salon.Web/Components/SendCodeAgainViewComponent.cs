using Microsoft.AspNetCore.Mvc;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Code;

namespace Salon.Web.Components;

/// <summary>
/// "Didn't get it? Send again" under the form of every page a client types a code on (ADR 0166). Renders nothing for an
/// attempt that cannot have another code. The attempt and the page are those of the address: every code page ends in the id
/// of its attempt. A view component, not a slice: seven code pages show it.
/// </summary>
public sealed class SendCodeAgainViewComponent(IDispatcher dispatcher, ILocalizationService localizer) : ViewComponent
{
    /// <param name="form">The id of the code form, whose fields go along; null where the page has none, as the code expired.</param>
    /// <param name="back">The way back the page carries, if any.</param>
    public async Task<IViewComponentResult> InvokeAsync(string? form = null, string? back = null)
    {
        if (!Guid.TryParse(RouteData.Values["id"] as string, out var id) || await dispatcher.SendAsync(new CodeAgainQuery(id), HttpContext.RequestAborted) is not { } again)
        {
            return Content(string.Empty);
        }

        var pressed = ViewContext.TempData[CodeAgainReply.TempDataKey] as string;
        var problem = pressed switch
        {
            nameof(CodeAgainOutcome.TooSoon) when again.WaitSeconds > 0 => localizer.Plural("Booking.Public.Again.Wait", again.WaitSeconds),
            CodeAgainReply.NotSent => localizer[CodeNotSentReply.MessageKey],
            _ => null,
        };
        return View(new SendCodeAgainViewModel(
            Request.Path + CodeAgainReply.PathSuffix,
            form,
            back,
            again.WaitSeconds,
            again.IsLimitReached || pressed == nameof(CodeAgainOutcome.LimitReached) ? localizer[again.Channel == CodeChannel.Email ? "Booking.Public.Again.LimitEmail" : "Booking.Public.Again.LimitText"] : null,
            pressed == nameof(CodeAgainOutcome.Sent),
            problem));
    }
}

/// <param name="Form">The code form the button belongs to; null when it needs a form of its own.</param>
/// <param name="WaitSeconds">How long the button is not ready yet; zero when it is.</param>
/// <param name="Limit">Why no more codes go for now; null while they do.</param>
/// <param name="Problem">Why the last press sent nothing.</param>
public sealed record SendCodeAgainViewModel(string Path, string? Form, string? ReturnPath, int WaitSeconds, string? Limit, bool JustSent, string? Problem);