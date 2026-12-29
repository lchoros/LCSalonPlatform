using System.Globalization;
using NodaTime;
using Salon.Core.Payments;
using Salon.Services.Formatting;
using Salon.Services.Localization;
using Salon.Services.Payments;

namespace Salon.Web.Framework.Booking;

/// <summary>What a client is told about the money of a visit they cancel or have cancelled (ADR 0173), on the cancel page and on "My bookings".</summary>
public static class MoneyBackText
{
    /// <summary>Before they confirm; null when they have paid nothing. A late one says who decides, never that it is lost.</summary>
    public static string? BeforeCancelling(ILocalizationService localizer, VisitMoney money, bool late, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(money);
        if (money.Held is not { } held)
        {
            return null;
        }

        var text = localizer.Format($"Booking.MoneyBack.Before.{(late ? "Late" : "InTime")}.{(money.OnlyDeposit ? "Deposit" : "Paid")}", held.ToDisplayString(culture));
        return money.ByVoucher ? $"{text} {localizer["Booking.MoneyBack.Voucher"]}" : text;
    }

    /// <summary>How the money of a cancelled visit stands, one sentence for each line.</summary>
    public static IReadOnlyList<string> Lines(ILocalizationService localizer, CancelledVisitMoney visit, DateTimeZone zone, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(zone);
        var held = visit.Held.ToDisplayString(culture);
        string Day(Instant? at) => at?.InZone(zone).Date.ToString("d MMMM yyyy", culture) ?? string.Empty;

        var lines = new List<string>(4);
        if (visit.State != MoneyBackState.GivenBack)
        {
            lines.Add(localizer.Format($"Booking.MoneyBack.State.{visit.State}", held, Day(visit.AskedAt)));
        }

        if (visit.ByVoucher && visit.State is MoneyBackState.Due or MoneyBackState.SalonDecides or MoneyBackState.Asked)
        {
            lines.Add(localizer["Booking.MoneyBack.Voucher"]);
        }

        if (visit.State == MoneyBackState.Kept && visit.SalonNote is { } note)
        {
            lines.Add(localizer.Format("Booking.MoneyBack.SalonNote", note));
        }

        if (visit.GivenBack.Amount > 0m)
        {
            lines.Add(localizer.Format("Booking.MoneyBack.State.GivenBack", visit.GivenBack.ToDisplayString(culture), Day(visit.GivenBackAt)));
        }

        return lines;
    }
}