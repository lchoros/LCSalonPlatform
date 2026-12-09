using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Handlers;
using Salon.Mobile.Configuration;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Booking;
using Salon.Mobile.Core.Demo;
using Salon.Mobile.Core.Localization;
using Salon.Mobile.Core.Navigation;
using Salon.Mobile.Core.Screens.Code;
using Salon.Mobile.Core.Screens.Details;
using Salon.Mobile.Core.Screens.Done;
using Salon.Mobile.Core.Screens.Services;
using Salon.Mobile.Core.Screens.Staff;
using Salon.Mobile.Core.Screens.Time;
using Salon.Mobile.Navigation;
using Salon.Mobile.Screens;

namespace Salon.Mobile;

public static class MauiProgram
{
    /// <summary>How long each answer of the demo takes, so the "on its way" states can be seen.</summary>
    private static readonly TimeSpan DemoLatency = TimeSpan.FromMilliseconds(300);

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        var settings = AppSettings.Load(typeof(MauiProgram).Assembly);
        var services = builder.Services;
        services.AddSingleton(settings);
        services.AddSingleton(settings.Salon);
        AddBookingApi(services, settings);
        AddScreens(services);

        services.AddSingleton<AppShell>();
        services.AddTransient<ServicesPage>();
        services.AddTransient<StaffPage>();
        services.AddTransient<TimePage>();
        services.AddTransient<DetailsPage>();
        services.AddTransient<CodePage>();
        services.AddTransient<DonePage>();

        PlainFields();
        return builder.Build();
    }

    /// <summary>
    /// The salon's API over HTTP, one <see cref="HttpClient"/> for the app's life (the client keeps its own timeout,
    /// SalonAppOptions.Timeout); or, with "Demo": true, the made-up salon of Salon.Mobile.Core/Demo that needs no server.
    /// </summary>
    private static void AddBookingApi(IServiceCollection services, AppSettings settings)
    {
#if DEBUG
        if (Shots.ShotRun.IsOn)
        {
            services.AddSingleton<IBookingApi>(Shots.ShotApi.Create());
            return;
        }
#endif
        if (settings.Demo)
        {
            services.AddSingleton<IBookingApi>(new DemoBookingApi(TimeProvider.System, DemoLatency));
            return;
        }

        services.AddSingleton(_ => NewHttpClient(settings));
        services.AddSingleton<IBookingApi, BookingApiClient>();
    }

    /// <summary>
    /// The client keeps its own timeout (SalonAppOptions.Timeout). In Debug, a dev host under "localhost" is reached
    /// through <see cref="LocalHostHandler"/>, so the salon is still found by its host name from a phone or emulator.
    /// </summary>
    private static HttpClient NewHttpClient(AppSettings settings)
    {
#if DEBUG
        if (LocalHostHandler.IsLocal(settings.Salon.BaseAddress))
        {
            return new HttpClient(new LocalHostHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        }
#endif
        return new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>
    /// The Core's screen models (Salon.Mobile.Core/Screens) and what they share. Singletons: one booking is made at a
    /// time; the service list serves both its own page and the "add another service" page; each page calls its screen's
    /// LoadAsync when it appears, on the main thread. TimeScreen is IDisposable and goes with the container.
    /// </summary>
    private static void AddScreens(IServiceCollection services)
    {
        services.AddSingleton<IAppText>(_ => new AppText());
        services.AddSingleton<BookingSession>();
        services.AddSingleton<INavigator, ShellNavigator>();
        services.AddSingleton<ServicesScreen>();
        services.AddSingleton<StaffScreen>();
        services.AddSingleton<TimeScreen>();
        services.AddSingleton<DetailsScreen>();
        services.AddSingleton<CodeScreen>();
        services.AddSingleton<DoneScreen>();
    }

    /// <summary>Entries sit inside a drawn field (Styles.xaml, "Field"), so the platform's own underline or box goes.</summary>
    private static void PlainFields()
    {
        EntryHandler.Mapper.AppendToMapping("PlainField", (handler, _) =>
        {
#if ANDROID
            handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
#elif WINDOWS
            handler.PlatformView.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
#endif
        });
    }
}