using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Salon.Data;
using Salon.Data.Tenancy;
using Salon.Services;
using Salon.Services.Clients;
using Salon.Services.Events;
using Salon.Services.Localization;
using Salon.Services.Security;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Legal;
using Salon.Web.Framework.Mvc;
using Salon.Web.Framework.Pipeline;
using Salon.Web.Framework.Security;
using Salon.Web.Framework.Tenancy;

namespace Salon.Web.Framework.Infrastructure;

public static class SalonFrameworkServiceCollectionExtensions
{
    /// <summary>
    /// Wires the data layer, cross-slice services, the request pipeline, the event outbox and MVC with the Features/
    /// view convention. <paramref name="sliceAssemblies"/> are scanned for request handlers, validators, events and
    /// consumers and read for embedded localization resources (pass the host assembly).
    /// </summary>
    public static IServiceCollection AddSalonFramework(
        this IServiceCollection services,
        IConfiguration configuration,
        params Assembly[] sliceAssemblies)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
        EnsureTenantSafeConnectionString(connectionString);

        services.AddSalonServices();
        services.AddLocalizationResources(sliceAssemblies);

        // Polish letters (ą, ś, ł, ...) and typographic punctuation ship as UTF-8 instead of &#x105; entities.
        services.AddWebEncoders(o => o.TextEncoderSettings = new TextEncoderSettings(
            UnicodeRanges.BasicLatin,
            UnicodeRanges.Latin1Supplement,
            UnicodeRanges.LatinExtendedA,
            UnicodeRanges.LatinExtendedB,
            UnicodeRanges.GeneralPunctuation));
        services.AddOptions<FeaturesOptions>().BindConfiguration(FeaturesOptions.SectionName);
        services.AddOptions<OperatorOptions>().BindConfiguration(OperatorOptions.SectionName);
        services.AddOptions<TenancyOptions>().BindConfiguration(TenancyOptions.SectionName)
            .PostConfigure(o =>
            {
                if (o.BaseDomains.Count == 0)
                {
                    o.BaseDomains.Add(TenancyOptions.DefaultBaseDomain);
                }
            });
        services.AddScoped<TenantCommandInterceptor>();
        services.AddDbContext<SalonDbContext>((provider, options) =>
            options.UseNpgsql(connectionString, npgsql => npgsql.UseNodaTime())
                   .UseSnakeCaseNamingConvention()
                   .AddInterceptors(provider.GetRequiredService<TenantCommandInterceptor>()));

        services.AddHttpContextAccessor();
        // The requests two faces of one use case share (the time page and the booking API, ADR 0097) live in this
        // assembly, so that neither slice references the other (CLAUDE.md rule 3); their handlers and validators join.
        services.AddSalonPipeline([.. sliceAssemblies, typeof(SalonFrameworkServiceCollectionExtensions).Assembly]);
        services.AddSalonEvents(sliceAssemblies);
        // Public booking (ADR 0014): absolute links for SMS/email and the per-address limits on the code endpoints.
        services.AddSalonPublicBooking();
        // A client's own pages (ADR 0083): the session cookie that is not the staff cookie.
        services.AddSingleton<IClientPortalSession, ClientPortalSessionCookie>();
        // The codes somebody entered before choosing a password (ADR 0159).
        services.AddSingleton<IClientAccountProofCookie, ClientAccountProofCookie>();
        // "Continue with Google" (ADR 0163). Its HTTP client writes no log lines of its own.
        services.AddOptions<GoogleOptions>().BindConfiguration(GoogleOptions.SectionName);
        services.AddSingleton<IGoogleSignInTickets, GoogleSignInTickets>();
        services.AddHttpClient<IGoogleIdentity, GoogleIdentity>(GoogleIdentity.Configure).RemoveAllLoggers();
        // The same sign-in as the booking flow asks about it (ADR 0102): flag, salon and cookie in one question.
        services.AddScoped<IClientSignIn, ClientSignIn>();
        // Whether the service layer may make and open personal links to those pages (ADR 0113): the same flag.
        services.AddSingleton<Salon.Services.ClientPortal.IClientPortalAvailability, ClientPortalAvailability>();
        services.AddSingleton<Salon.Services.Booking.ITextCodeAvailability, Booking.TextCodeAvailability>();

        // Field encryption for client health notes (ADR 0011) rides on the Data Protection key ring that cookies and
        // anti-forgery already use, under its own purpose string; the client service needs it, so both register here.
        services.AddDataProtection();
        services.AddSingleton<IFieldEncryptor, DataProtectionFieldEncryptor>();
        services.AddSalonClients();

        // Validation is FluentValidation's job (ADR 0003) with localized messages; MVC must not add its own English
        // "The X field is required." for non-nullable reference properties before the pipeline runs.
        //
        // Every POST, PUT, PATCH and DELETE asks for the anti-forgery token unless its controller says otherwise in so
        // many words ([IgnoreAntiforgeryToken]: the JSON booking API and the payment provider's webhook, which read no
        // cookie). A form added without [ValidateAntiForgeryToken] is protected all the same.
        services.AddControllersWithViews(o =>
        {
            o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
        });
        services.Configure<RazorViewEngineOptions>(options =>
            options.ViewLocationExpanders.Add(new FeatureViewLocationExpander()));

        return services;
    }

    /// <summary>
    /// The tenant setting no longer lives in the session (ADR 0090), so a connection handed on carries nothing of a tenant.
    /// The refusal of "No Reset On Close" and "Multiplexing" from ADR 0002 stays all the same, as a second guard: a
    /// connection that keeps any session state of its previous user is not something isolation should have to survive.
    /// </summary>
    internal static void EnsureTenantSafeConnectionString(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (builder.NoResetOnClose || builder.Multiplexing)
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Default must not set 'No Reset On Close' or 'Multiplexing'; tenant isolation depends on the pool reset (ADR 0002).");
        }
    }
}