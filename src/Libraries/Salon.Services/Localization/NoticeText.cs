using Salon.Core.Payments;

namespace Salon.Services.Localization;

/// <summary>A sentence that carries the free period of the cancellation policy (ADR 0173): in days when it is whole days, else in hours.</summary>
public static class NoticeText
{
    public const string DaysSuffix = "Days";

    /// <summary><paramref name="key"/> for hours, or the same key ending in "Days", in its form for the count.</summary>
    public static string Notice(this ILocalizationService localizer, string key, int hours)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var period = NoticePeriod.From(hours);
        return localizer.Plural(period.Unit == NoticeUnit.Days ? key + DaysSuffix : key, period.Count);
    }
}