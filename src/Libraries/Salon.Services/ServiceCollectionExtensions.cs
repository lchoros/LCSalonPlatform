using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Salon.Core.Messaging;
using Salon.Core.Payments;
using Salon.Core.Tasks;
using Salon.Core.Tenancy;
using Salon.Services.Appointments;
using Salon.Services.Availability;
using Salon.Services.Booking;
using Salon.Services.Caching;
using Salon.Services.Catalog;
using Salon.Services.Localization;
using Salon.Services.Locations;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Services.Payments;
using Salon.Services.Products;
using Salon.Services.Reports;
using Salon.Services.Seeding;
using Salon.Services.Settings;
using Salon.Services.Tasks;
using Salon.Services.Tenancy;

namespace Salon.Services;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers cross-slice services: clock, tenant context, cache, settings, availability and booking, schedule tasks, localization, message templates, email.
    /// Resource sources for localization are added per assembly with <see cref="LocalizationServiceCollectionExtensions.AddLocalizationResources"/>.
    /// Events and the outbox are added per assembly with <see cref="Events.EventsServiceCollectionExtensions.AddSalonEvents"/>.
    /// </summary>
    public static IServiceCollection AddSalonServices(this IServiceCollection services)
    {
        services.AddSingleton<IClock>(SystemClock.Instance);
        services.AddSingleton<ILocalizationService, LocalizationService>();

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<IMutableTenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddMemoryCache();
        services.AddSingleton<IStaticCacheManager, MemoryCacheManager>();
        services.AddScoped<ITenantLookup, TenantLookup>();
        services.AddSingleton<ITenantScopeRunner, TenantScopeRunner>();

        services.AddScoped<ScheduleTaskRunner>();
        services.AddScoped<IScheduleTask, HeartbeatTask>();
        services.AddScoped<ISettingService, SettingService>();
        services.AddScoped<IServiceOfferingResolver, ServiceOfferingResolver>();
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        // Whose rule a deposit follows (ADR 0170): the booking and every page that says one ask it.
        services.AddScoped<IDepositTermsService, DepositTermsService>();
        services.AddScoped<IBookingService, BookingService>();
        services.AddScoped<IVisitOutcomeService, VisitOutcomeService>();
        services.AddScoped<INoShowService, NoShowService>();
        services.AddScoped<ISetupProgressService, SetupProgressService>();
        services.AddScoped<IWaitlistService, WaitlistService>();
        services.AddScoped<IWaitlistOfferService, WaitlistOfferService>();
        services.AddScoped<Staff.IStaffPhotoService, Staff.StaffPhotoService>();
        // Which login belongs to which person (ADR 0125): the team forms, the landing, the menu and "My day" ask it.
        services.AddScoped<Staff.IStaffLoginService, Staff.StaffLoginService>();
        // What somebody who leaves the team leaves behind (ADR 0162); needs IUserService (registered by the host) at resolve time.
        services.AddScoped<Staff.IStaffLeavingService, Staff.StaffLeavingService>();
        services.AddScoped<IServicePhotoService, ServicePhotoService>();
        services.AddScoped<ISalonPhotoService, SalonPhotoService>();
        services.AddScoped<ISalonLogoService, SalonLogoService>();
        // Emails or texts the code (ADR 0149); needs ITextCodeAvailability (Web.Framework) at resolve time.
        services.AddScoped<IVerificationCodeSender, VerificationCodeSender>();
        services.AddScoped<ICodeAttempts, CodeAttempts>();
        // Needs IClientService (registered by the host next to the field encryptor) and IPublicUrlBuilder (Web.Framework) at resolve time.
        services.AddScoped<IOnlineClientCards, OnlineClientCards>();
        services.AddScoped<IPublicBookingService, PublicBookingService>();
        services.AddScoped<IBookingEmailProofService, BookingEmailProofService>();
        services.AddScoped<IVisitOwnerService, VisitOwnerService>();
        services.AddScoped<IPublicWaitlistService, PublicWaitlistService>();
        // "My bookings" for a client (ADR 0083): the same code, proving a number instead of carrying a booking.
        services.AddScoped<ClientPortal.IClientPortalService, ClientPortal.ClientPortalService>();
        // Email and password for clients (ADR 0159): needs IPasswordHashing (Web.Framework) at resolve time.
        services.AddScoped<ClientPortal.IClientLoginService, ClientPortal.ClientLoginService>();
        services.AddScoped<ClientPortal.IClientPasswordChangedEmail, ClientPortal.ClientPasswordChangedEmail>();
        services.AddScoped<ClientPortal.IClientPasswordService, ClientPortal.ClientPasswordService>();
        // A personal link to those pages (ADR 0113): needs IClientPortalAvailability and IPublicUrlBuilder (Web.Framework) at resolve time.
        services.AddScoped<ClientPortal.IClientAccessLinkService, ClientPortal.ClientAccessLinkService>();
        services.AddScoped<IScheduleTask, ClientPortal.ClientAccessLinkCleanupTask>();
        services.AddOptions<DemoOptions>().BindConfiguration(DemoOptions.SectionName);
        services.AddSingleton<EmbeddedMessageTemplateDefaults>();
        services.AddScoped<IMessageTemplateService, MessageTemplateService>();
        services.AddScoped<AppointmentMessageReader>();
        services.AddScoped<AppointmentNotifier>();
        // The HTML part of every email to a client, with the salon's logo (ADR 0132): needs IPublicUrlBuilder (Web.Framework) at resolve time.
        services.AddScoped<IClientEmailHtml, ClientEmailHtml>();
        // Reminders (ADR 0020): needs IPublicUrlBuilder (Web.Framework) at resolve time, like the public booking service.
        services.AddScoped<IAppointmentReminderService, AppointmentReminderService>();
        services.AddScoped<IScheduleTask, AppointmentReminderTask>();
        services.AddScoped<IScheduleTask, Appointments.WaitlistPassOnTask>();
        services.AddScoped<IDailySummaryService, DailySummaryService>();
        services.AddScoped<IScheduleTask, DailySummaryTask>();
        // The client account (ADR 0022): needs the payment plugin the host registers, at resolve time.
        services.AddScoped<IClientAccountService, ClientAccountService>();
        services.AddScoped<IMoneyBackService, MoneyBackService>();
        // No online gateway unless a plugin replaces this (ADR 0082): the booking flow then takes no money, as before.
        services.TryAddSingleton<IOnlineDepositCheckout, NoOnlineDepositCheckout>();
        services.AddScoped<IReceiptService, ReceiptService>();
        services.AddScoped<ICashUpService, CashUpService>();
        services.AddScoped<IMethodCorrectionService, MethodCorrectionService>();
        services.AddScoped<IPaymentMethodService, PaymentMethodService>();
        services.AddScoped<ICounterSaleService, CounterSaleService>();
        services.AddScoped<IGiftVoucherService, GiftVoucherService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<ITodayService, TodayService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<Privacy.IPrivacyNoticeService, Privacy.PrivacyNoticeService>();
        services.AddScoped<IStockService, StockService>();
        services.AddScoped<Products.Import.IProductImportService, Products.Import.ProductImportService>();
        services.AddScoped<Catalog.Import.IServiceImportService, Catalog.Import.ServiceImportService>();
        services.AddScoped<Appointments.Import.IAppointmentImportService, Appointments.Import.AppointmentImportService>();
        // The demo pictures are files embedded in this assembly by name (ADR 0100); none is required.
        services.AddSingleton<IDemoPhotoSource, EmbeddedDemoPhotoSource>();
        services.AddScoped<DemoSeeder>();

        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SectionName);
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSmsProviderSelection();
        return services;
    }
}