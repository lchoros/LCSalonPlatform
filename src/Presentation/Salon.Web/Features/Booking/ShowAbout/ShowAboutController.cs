using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Core.Staff;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.ShowAbout;

/// <summary>
/// <c>/about</c> on a salon's address (ADR 0108): who the salon is, what it offers, how to reach it, when it is open
/// and the way to book. No sign-in. The bare platform domain has no such page.
/// </summary>
[RequireTenant]
[Route("about")]
public sealed class ShowAboutController(IDispatcher dispatcher) : SalonControllerBase
{
    /// <summary>The way to book: the service list, which is the price list too (ADR 0094).</summary>
    public const string BookPath = PublicBookingDefaults.BookPath;

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
        => View(await dispatcher.SendAsync(new ShowAboutQuery(), cancellationToken));
}

/// <summary>How the "About us" page words what it shows (ADR 0108, ADR 0043): kept out of the view.</summary>
public static class AboutText
{
    /// <summary>"Open now · closes 18:00", "Closed now · opens at 09:30" or "Closed now · opens Tue 09:30".</summary>
    public static string Status(ILocalizationService localizer, OpenState state)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(state);
        return state switch
        {
            { IsOpen: true } => localizer.Format("Booking.About.OpenNow", state.Time.ToClockTime()),
            { IsToday: true } => localizer.Format("Booking.About.OpensToday", state.Time.ToClockTime()),
            _ => localizer.Format("Booking.About.OpensOn", localizer[$"Common.DayShort.{state.Day}"], state.Time.ToClockTime()),
        };
    }

    /// <summary>The class that colours the status: green while open, grey while closed.</summary>
    public static string StatusClass(OpenState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.IsOpen ? "about-status is-open" : "about-status is-closed";
    }

    /// <summary>"09:30 – 18:00", or "Closed".</summary>
    public static string Hours(ILocalizationService localizer, OpeningDay day)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(day);
        return day.Hours is { } hours ? $"{hours.Start.ToClockTime()} – {hours.End.ToClockTime()}" : localizer["Booking.About.Closed"];
    }

    public static string Day(ILocalizationService localizer, OpeningDay day)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(day);
        return localizer[$"Common.Day.{day.Day}"];
    }

    public static string Amenity(ILocalizationService localizer, Amenities amenity)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer[$"Booking.About.Amenity.{amenity}"];
    }
}