using Salon.Mobile.Core.Booking;
using Salon.Mobile.Core.Navigation;
using Salon.Mobile.Screens;

namespace Salon.Mobile.Navigation;

/// <summary>
/// The Core's <see cref="INavigator"/> over Shell. The service list is the root; the other screens are pushed on it.
/// Going to a screen that is already open underneath goes back to it (the code screen's "pick another time" returns to
/// the time screen the client came from); the confirmation replaces everything but the root. The service list is
/// shown over the time screen while the visit is being added to (<see cref="BookingSession.IsAdding"/>), and as the
/// root otherwise. Every move runs on the main thread.
/// </summary>
internal sealed class ShellNavigator(BookingSession session) : INavigator
{
    public const string ServicesRoute = "services";
    public const string AddServiceRoute = "add";
    public const string TimeRoute = "time";
    public const string DetailsRoute = "details";
    public const string CodeRoute = "code";
    public const string DoneRoute = "done";

    public static void RegisterRoutes()
    {
        Routing.RegisterRoute(AddServiceRoute, typeof(ServicesPage));
        Routing.RegisterRoute(TimeRoute, typeof(TimePage));
        Routing.RegisterRoute(DetailsRoute, typeof(DetailsPage));
        Routing.RegisterRoute(CodeRoute, typeof(CodePage));
        Routing.RegisterRoute(DoneRoute, typeof(DonePage));
    }

    public Task ShowServicesAsync()
    {
        return OnMainThread(() =>
        {
            if (!session.IsAdding)
            {
                return Shell.Current.GoToAsync($"//{ServicesRoute}");
            }

            var stack = Shell.Current.Navigation.NavigationStack;
            return stack.Count > 1 && stack[^1] is ServicesPage ? Task.CompletedTask : Shell.Current.GoToAsync(AddServiceRoute);
        });
    }

    public Task ShowTimeAsync()
    {
        return OnMainThread(() => BackToOrPush<TimePage>(TimeRoute));
    }

    public Task ShowDetailsAsync()
    {
        return OnMainThread(() => BackToOrPush<DetailsPage>(DetailsRoute));
    }

    public Task ShowCodeAsync()
    {
        return OnMainThread(() => BackToOrPush<CodePage>(CodeRoute));
    }

    public Task ShowDoneAsync()
    {
        return OnMainThread(() => Shell.Current.GoToAsync($"//{ServicesRoute}/{DoneRoute}"));
    }

    public Task OpenInBrowserAsync(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return OnMainThread(() => Browser.Default.OpenAsync(address, BrowserLaunchMode.SystemPreferred));
    }

    /// <summary>Back to the page when it is open underneath (pop what is above it), forward to it otherwise.</summary>
    private static Task BackToOrPush<TPage>(string route)
        where TPage : Page
    {
        var shell = Shell.Current;
        var stack = shell.Navigation.NavigationStack;
        for (var i = stack.Count - 1; i >= 1; i--)
        {
            if (stack[i] is TPage)
            {
                var above = stack.Count - 1 - i;
                return above == 0 ? Task.CompletedTask : shell.GoToAsync(string.Join('/', Enumerable.Repeat("..", above)));
            }
        }

        return shell.GoToAsync(route);
    }

    private static Task OnMainThread(Func<Task> work)
    {
        return MainThread.InvokeOnMainThreadAsync(work);
    }
}