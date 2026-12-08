using System.Reflection;
using Microsoft.AspNetCore.Mvc;

namespace Salon.Tests.Architecture;

/// <summary>
/// Every POST, PUT, PATCH and DELETE asks for the anti-forgery token by default (a global filter, ADR 0106). Opting
/// out is said in so many words and only where nothing is changed on a cookie's word: the JSON booking API (ADR 0097),
/// the payment provider's webhook (ADR 0082), and the error and status pages, which the pipeline re-executes with the
/// failed request's own method. A new opt-out has to be added to this list on purpose.
/// </summary>
public class AntiForgeryOptOutTests
{
    private static readonly string[] MayOptOut =
    [
        "Salon.Web.Features.Api.",
        "Salon.Web.Features.Payments.StripeWebhook.",
        "Salon.Web.Controllers.HomeController",
    ];

    [Fact]
    public void Only_the_booking_api_the_payment_webhook_and_the_error_pages_opt_out_of_the_anti_forgery_token()
    {
        var optedOut = Assemblies.Web.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .Where(OptsOut)
            .Select(t => t.FullName!)
            .Order(StringComparer.Ordinal)
            .ToList();

        // The list is not empty by accident: if it were, the attribute was renamed and this test checks nothing.
        optedOut.ShouldNotBeEmpty();
        optedOut.Where(name => !MayOptOut.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))).ShouldBeEmpty();
    }

    private static bool OptsOut(Type controller)
        => controller.GetCustomAttributes<IgnoreAntiforgeryTokenAttribute>(inherit: true).Any()
            || controller.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Any(m => m.GetCustomAttributes<IgnoreAntiforgeryTokenAttribute>(inherit: true).Any());
}