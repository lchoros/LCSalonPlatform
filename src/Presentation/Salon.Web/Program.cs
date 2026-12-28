using Microsoft.EntityFrameworkCore;
using Salon.Data;
using Salon.Plugin.Import;
using Salon.Plugin.Payments.Manual;
using Salon.Plugin.Payments.Stripe;
using Salon.Plugin.Sms.Log;
using Salon.Plugin.Sms.Twilio;
using Salon.Services.Seeding;
using Salon.Web.Framework.Alerts;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Infrastructure;
using Salon.Web.Framework.Jobs;
using Salon.Web.Framework.Localization;
using Salon.Web.Framework.Plugins;
using Salon.Web.Framework.Tenancy;

var builder = WebApplication.CreateBuilder(args);

// Slices live in this assembly; their handlers and validators are discovered from it.
builder.Services.AddSalonFramework(builder.Configuration, typeof(Program).Assembly);
builder.Services.AddSalonAuthentication(builder.Configuration);

// Phase 1 plugins: record-only payments, log + Mailpit SMS, CSV client import. Real gateways arrive at M3 behind the same interfaces.
builder.Services.AddManualPaymentProvider();
// Stripe in test mode, for the deposit of an online booking only (ADR 0082). Inert unless Features:StripeDeposits is on
// and a test-mode key is configured; money taken on the floor stays with the manual provider above.
builder.Services.AddStripeDeposits();
builder.Services.AddLogSmsProvider();
// Real texts through Twilio (ADR 0142), only while Sms:Provider is Sms.Twilio; the log provider stays the default.
builder.Services.AddTwilioSms();
builder.Services.AddCsvClientImport();
builder.Services.AddCsvProductImport();
builder.Services.AddCsvServiceImport();
builder.Services.AddCsvAppointmentImport();
builder.Services.AddSalonPlugins();
builder.Services.AddSalonAlerts();
builder.Services.AddSalonJobs(builder.Configuration);

var app = builder.Build();

// Local development convenience; CI and tests migrate explicitly, production will use a migration bundle at M3.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Database.MigrateAsync();
}

// Development only: the studio-20 demo salon, created once and never touched again (see DemoSeeder).
if (app.Configuration.GetValue<bool>("Database:SeedDemo"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
}

// First of all: the limits per network address need the visitor's, not Cloudflare's (ADR 0164).
app.UseVisitorAddress();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// An empty 404, 403 or 429 becomes a page with a sentence and a way on (ADR 0087); the status itself is kept, and a
// caller that did not ask for HTML still gets the bare status.
app.UseStatusCodePagesWithReExecute("/Home/Status/{0}");

app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseSalonPlugins();
// Authentication first, so the tenant middleware can compare the cookie's tenant claim with the host's tenant (ADR 0009).
app.UseSalonAuthentication();
app.UseSalonTenancy();
// Hangfire's pages for the platform's operator, on the platform's address only (ADR 0143).
app.UseSalonJobsDashboard();
app.UseSalonLocalization();
app.UseSalonScheduleTasks();
app.UseAuthorization();

app.MapStaticAssets();

// For the outside monitor that tells the developer the site is down (ADR 0093): healthy only with the database reachable.
app.MapHealthChecks(AlertsServiceCollectionExtensions.HealthPath).AllowAnonymous();

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

/// <summary>Exposed so WebApplicationFactory in the integration and E2E tests can host the app.</summary>
public partial class Program;