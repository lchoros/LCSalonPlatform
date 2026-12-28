using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Tenancy;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>
/// The host with "Continue with Google" on (ADR 0163) and a pretend Google: a test-only page of this same server that
/// sends the browser back to the platform's address as Google does. Nothing reaches Google and no key is needed.
/// </summary>
public sealed class ClientGoogleAppFixture : KestrelAppFixture
{
    public PretendGoogle Google { get; } = new();

    /// <summary>The app's own links lead to this server's port, and the browser is sent to its pretend Google.</summary>
    public void UseOwnPort()
    {
        var own = new Uri(BaseUrl);
        var tenancy = HostServices.GetRequiredService<IOptions<TenancyOptions>>().Value;
        tenancy.PublicScheme = own.Scheme;
        tenancy.PublicPort = own.Port;
        Google.Platform = new UriBuilder(own) { Host = "app.localhost" }.Uri;
    }

    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Features:TextCodes"] = "false",
            ["Features:GetStarted"] = "true",
            ["Features:ClientPasswords"] = "true",
            ["Features:ClientGoogle"] = "true",
            ["Google:ClientId"] = "test-client",
            ["Google:ClientSecret"] = "test-secret",
        }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IGoogleIdentity>();
            services.AddSingleton<IGoogleIdentity>(Google);
            services.AddSingleton<IStartupFilter>(Google);
        });
    }
}

/// <summary>Google as the browser walk needs it: a page with one account to pick and a way to change one's mind.</summary>
public sealed class PretendGoogle : IGoogleIdentity, IStartupFilter
{
    private const string PagePath = "/test-only/pretend-google";

    public Uri Platform { get; set; } = new("http://app.localhost");

    public GoogleAccount? Account { get; set; }

    public Uri AuthorizeUrl(GoogleSignInRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Uri(Platform, QueryHelpers.AddQueryString(PagePath, "state", request.State));
    }

    public Task<GoogleAccount?> ExchangeAsync(string code, string codeVerifier, string nonce, CancellationToken cancellationToken = default)
        => Task.FromResult(Account);

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            app.Map(PagePath, page => page.Run(ServeAsync));
            next(app);
        };

    private static Task ServeAsync(HttpContext context)
    {
        var state = context.Request.Query["state"].ToString();
        string Back(string name, string value) => QueryHelpers.AddQueryString(ClientPortalDefaults.GoogleCallbackPath, new Dictionary<string, string?> { ["state"] = state, [name] = value }).Replace("&", "&amp;", StringComparison.Ordinal);
        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.WriteAsync(
            "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>Pretend Google</title></head>"
            + "<body><main><h1>Pretend Google (test only)</h1>"
            + $"<p><a data-testid=\"pretend-pick\" href=\"{Back("code", "pretend-code")}\">Pick this account</a></p>"
            + $"<p><a data-testid=\"pretend-cancel\" href=\"{Back("error", "access_denied")}\">Cancel</a></p>"
            + "</main></body></html>",
            context.RequestAborted);
    }
}