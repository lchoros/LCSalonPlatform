using Salon.Core.Payments;

namespace Salon.Web.Framework.Booking;

/// <summary>Paths and policy names of the public booking pages (ADR 0014). Slices and the URL builder reference these instead of repeating the strings.</summary>
public static class PublicBookingDefaults
{
    public const string BookPath = "/book";

    /// <summary>The salon's privacy notice (ADR 0063); the ShowPrivacyNotice slice owns the route.</summary>
    public const string PrivacyPath = "/privacy";

    /// <summary>The <c>staff</c> value in a booking address that says "anyone available" was chosen (ADR 0094).</summary>
    public const string AnyStaff = "any";

    /// <summary>The query value that names who the client books with (ADR 0094, ADR 0109).</summary>
    public const string StaffParameter = "staff";

    /// <summary>Rate-limiting policy on the details POST (the one that sends an SMS code): per address, see <see cref="PublicBookingOptions.SmsCodeRateLimit"/>.</summary>
    public const string SmsCodeRateLimitPolicy = "sms-code";

    /// <summary>Rate-limiting policy on the verify POST: per address, see <see cref="PublicBookingOptions.CodeVerifyRateLimit"/>.</summary>
    public const string CodeVerifyRateLimitPolicy = "code-verify";

    /// <summary>Rate-limiting policy on the page where a client chooses a password (ADR 0159): per address, see <see cref="PublicBookingOptions.AccountFormRateLimit"/>.</summary>
    public const string AccountFormRateLimitPolicy = "account-form";

    /// <summary>Rate-limiting policy on the pay step (ADR 0082), each of which opens a session at the payment gateway: per address, see <see cref="PublicBookingOptions.DepositPayRateLimit"/>.</summary>
    public const string DepositPayRateLimitPolicy = "deposit-pay";

    /// <summary>
    /// The service list with only what one person offers (ADR 0109): "Book with Anna" on the team page. A service from
    /// there opens the time page with that person.
    /// </summary>
    public static string BookWithPath(Guid staffMemberId) => $"{BookPath}?{StaffParameter}={staffMemberId}";

    /// <summary>The query value that brings a client back to the last step to see a deposit other than the one shown before (ADR 0170).</summary>
    public const string RecheckParameter = "recheck";

    /// <summary>The query value that has the confirmation say that the deposit is not the one shown before (ADR 0170).</summary>
    public const string DepositChangedParameter = "depositChanged";

    /// <summary>The last step for what was chosen: where a sign-in, a sign-out or a code comes back to.</summary>
    /// <param name="start">The slot as an ISO-8601 instant.</param>
    /// <param name="also">The further services, as <see cref="VisitBasket.Write"/> writes them.</param>
    /// <param name="with">Who does each of those, as <see cref="VisitBasket.WriteStaff"/> writes them.</param>
    public static string DetailsPath(Guid serviceId, string? start, Guid? staffMemberId, string? also, string? with)
        => $"{BookPath}/{serviceId}/details?start={Uri.EscapeDataString(start ?? string.Empty)}"
            + (staffMemberId is { } person ? $"&{StaffParameter}={person}" : string.Empty)
            + (string.IsNullOrEmpty(also) ? string.Empty : $"&{VisitBasket.Parameter}={Uri.EscapeDataString(also)}")
            + (string.IsNullOrEmpty(with) ? string.Empty : $"&{VisitBasket.StaffParameter}={Uri.EscapeDataString(with)}");

    /// <summary>The confirmation of an online booking (ADR 0014).</summary>
    public static string DonePath(Guid appointmentId) => $"{BookPath}/done/{appointmentId}";

    /// <summary>
    /// Where a client goes who has just booked. With a payment gateway on (ADR 0082) the pay step comes first; it passes
    /// straight on when no deposit is due. A deposit other than the one shown before is read on the confirmation first.
    /// </summary>
    public static string AfterBookingPath(Guid appointmentId, bool paysOnline, DepositChange deposit)
        => deposit != DepositChange.None ? $"{DonePath(appointmentId)}?{DepositChangedParameter}=true"
            : paysOnline ? PayDepositPath(appointmentId) : DonePath(appointmentId);

    /// <summary>The pay step of an online booking that asks for a deposit (ADR 0082): it sends the client on to the payment gateway.</summary>
    public static string PayDepositPath(Guid appointmentId) => $"{BookPath}/pay/{appointmentId}";

    /// <summary>Where the payment gateway sends the client back after paying (ADR 0082); the gateway adds its session id.</summary>
    public static string PayDepositReturnPath(Guid appointmentId) => $"{BookPath}/pay/{appointmentId}/return";

    public static string CancelPath(string publicToken) => $"{BookPath}/cancel/{Uri.EscapeDataString(publicToken)}";

    /// <summary>Where a client who cancelled late asks for their money back (ADR 0173); the answer is on <see cref="CancelPath"/>.</summary>
    public static string MoneyBackPath(string publicToken) => $"{CancelPath(publicToken)}/money-back";

    /// <summary>The page where the client behind the link picks another time (ADR 0021).</summary>
    public static string ChangePath(string publicToken) => $"{BookPath}/change/{Uri.EscapeDataString(publicToken)}";

    /// <summary>Where somebody who opened a visit's link shows that the visit is theirs (ADR 0154).</summary>
    public static string OwnerPath(string publicToken) => $"{BookPath}/mine/{Uri.EscapeDataString(publicToken)}";

    /// <summary>Prefix of the short address that messages carry (ADR 0031): <c>/v/{token}</c>, "v" for visit.</summary>
    public const string ShortLinkPrefix = "/v";

    /// <summary>
    /// The address put into texts and emails. It leads to <see cref="CancelPath"/>; it exists only to be short, so a
    /// confirmation with its link fits in one text.
    /// </summary>
    public static string ShortLinkPath(string publicToken) => $"{ShortLinkPrefix}/{Uri.EscapeDataString(publicToken)}";
}