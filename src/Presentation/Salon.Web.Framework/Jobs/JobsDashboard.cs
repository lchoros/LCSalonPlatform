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

    private sealed class CheckedAbove : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context) => true;
    }
}