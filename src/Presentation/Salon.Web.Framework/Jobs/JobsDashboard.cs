using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Services.Events;

namespace Salon.Web.Framework.Jobs;

/// <summary>
/// Hangfire's dashboard for the platform's operator (ADR 0143), at <see cref="Path"/>: the queue, scheduled, running,
/// failed and recurring jobs of every salon. It answers on the platform's address only, never on a salon's, asks the
/// browser for the operator's name and password from <see cref="OpsOptions"/>, and is read-only: it shows jobs and
/// offers nothing that runs, retries or deletes one.
/// </summary>
public static class JobsDashboard
{
    public const string Path = "/ops/jobs";

    public const string Title = "Bookleo jobs";

    private const string Challenge = "Basic realm=\"Bookleo operations\", charset=\"UTF-8\"";

    /// <summary>Runs after tenancy is resolved, so the host is known to be the platform's.</summary>
    public static IApplicationBuilder UseSalonJobsDashboard(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        AddOutboxMetricsOnce();

        app.UseWhen(context => context.Request.Path.StartsWithSegments(Path), dashboard =>
        {
            dashboard.Use(async (context, next) =>
            {
                var settings = context.RequestServices.GetRequiredService<IOptionsMonitor<OpsOptions>>().CurrentValue;
                if (context.RequestServices.GetRequiredService<ITenantContext>().TenantId is not null || !settings.IsConfigured)
                {
                    // A salon's address, or a server with no operator: as if there were nothing here.
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["X-Robots-Tag"] = "noindex";
                if (!IsOperator(context.Request, settings))
                {
                    // The body keeps the site's status pages away, which would drop the challenge.
                    context.Features.Get<IStatusCodePagesFeature>()?.Enabled = false;
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.WWWAuthenticate = Challenge;
                    await context.Response.WriteAsync("Sign in to see the jobs.", context.RequestAborted);
                    return;
                }

                await next(context);
            });
            dashboard.UseHangfireDashboard(Path, new DashboardOptions
            {
                // The operator was checked above; Hangfire's own default would allow local requests only.
                Authorization = [new CheckedAbove()],
                IsReadOnlyFunc = _ => true,
                DashboardTitle = Title,
                AppPath = "/",
                DisplayStorageConnectionString = false,
            });
        });

        return app;
    }

    /// <summary>The Basic credentials match the settings; compared in constant time so the answer's speed tells nothing.</summary>
    private static bool IsOperator(HttpRequest request, OpsOptions settings)
    {
        if (!AuthenticationHeaderValue.TryParse(request.Headers.Authorization, out var header)
            || !string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
            || header.Parameter is not { } parameter)
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(parameter));
        }
        catch (FormatException)
        {
            return false;
        }

        var colon = decoded.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return false;
        }

        // Both compared, always, so a right name with a wrong password takes as long as a wrong name.
        var name = Same(decoded[..colon], settings.Username);
        var password = Same(decoded[(colon + 1)..], settings.Password);
        return name & password;
    }

    private static bool Same(string given, string expected)
        => CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    private static int _outboxMetricsAdded;

    /// <summary>
    /// The outbox's numbers on the dashboard's first page (ADR 0143): texts and emails travel in the outbox, not as
    /// Hangfire jobs, so without these a message that gave up after its last try would show nowhere. Hangfire keeps its
    /// metrics in one list for the whole process, so they are added once however many hosts start (tests start many).
    /// </summary>
    private static void AddOutboxMetricsOnce()
    {
        if (Interlocked.Exchange(ref _outboxMetricsAdded, 1) == 1)
        {
            return;
        }

        GlobalConfiguration.Configuration.UseDashboardMetrics(
            OutboxMetric("bookleo:outbox:waiting", "Outbox waiting", counts => counts.Waiting, MetricStyle.Info),
            OutboxMetric("bookleo:outbox:retrying", "Outbox retrying", counts => counts.Retrying, MetricStyle.Warning),
            OutboxMetric("bookleo:outbox:given-up", "Outbox given up", counts => counts.GivenUp, MetricStyle.Danger));
    }

    private static DashboardMetric OutboxMetric(string name, string title, Func<OutboxCounts, int> pick, MetricStyle whenAny)
        => new(name, title, page =>
        {
            var value = pick(OutboxCountsFor(page.Context.GetHttpContext()));
            return new Metric(value) { Style = value > 0 ? whenAny : MetricStyle.Default, Highlighted = value > 0 && whenAny == MetricStyle.Danger };
        });

    /// <summary>One count per request, however many of the three metrics ask.</summary>
    private static OutboxCounts OutboxCountsFor(HttpContext context)
    {
        const string Key = "Bookleo.OutboxCounts";
        if (context.Items[Key] is not OutboxCounts counts)
        {
            counts = context.RequestServices.GetRequiredService<IOutboxStatus>().Count();
            context.Items[Key] = counts;
        }

        return counts;
    }

    private sealed class CheckedAbove : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context) => true;
    }
}