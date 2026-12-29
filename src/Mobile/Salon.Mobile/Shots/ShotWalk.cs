using Microsoft.Extensions.DependencyInjection;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Demo;
using Salon.Mobile.Core.Screens.Code;
using Salon.Mobile.Core.Screens.Details;
using Salon.Mobile.Core.Screens.Done;
using Salon.Mobile.Core.Screens.Services;
using Salon.Mobile.Core.Screens.Staff;
using Salon.Mobile.Core.Screens.Time;
using Salon.Mobile.Screens;

namespace Salon.Mobile.Shots;

/// <summary>
/// One booking on the demo salon, step by step, the way a client's taps would make it: through the same screen models
/// and the same navigation the pages use (no pixel clicks), with a picture after each step (<see cref="ShotRun"/>).
/// Each wait has its own limit, so a screen that never comes ends the run instead of hanging it. The app as shipped offers
/// one service a visit (SalonAppOptions.SeveralServices off); with the switch on (<c>--several-services</c>) the walk also
/// pictures "Add another service" and saves into a <c>several-services</c> folder inside the one named.
/// </summary>
internal sealed partial class ShotWalk(Window window, string folder)
{
    private static readonly TimeSpan StepLimit = TimeSpan.FromSeconds(20);

    /// <summary>Long enough for a page to slide in, a sheet to rise and the text to be laid out.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(900);

    /// <summary>How soon after a tap the "on its way" state is pictured (the demo answers after ShotRun.Latency).</summary>
    private static readonly TimeSpan InFlight = TimeSpan.FromMilliseconds(400);

    private const string SeveralServicesFolder = "several-services";

    private readonly IServiceProvider _services = IPlatformApplication.Current?.Services ?? throw new InvalidOperationException("The app has no services yet.");
    private string? _severalServicesFolder;
    private int _count;

    private bool SeveralServices => Get<SalonAppOptions>().SeveralServices;

    public async Task<int> RunAsync()
    {
        var services = Get<ServicesScreen>();
        var staff = Get<StaffScreen>();
        var time = Get<TimeScreen>();
        var details = Get<DetailsScreen>();
        var code = Get<CodeScreen>();
        var done = Get<DoneScreen>();
        if (SeveralServices)
        {
            _severalServicesFolder = Directory.CreateDirectory(Path.Combine(folder, SeveralServicesFolder)).FullName;
            ShotRun.Log($"Several services are on: pictures go to {_severalServicesFolder}.");
        }

        // The service list: the first answer is "offline" (ShotApi), then Try again, the list, the search, the options.
        await UntilAsync("the service list to fail", () => Shell.Current?.CurrentPage is ServicesPage && services.HasError);
        await FitWindowAsync();
        await ShootAsync("services-offline");

        var retry = services.RetryAsync();
        await Task.Delay(InFlight);
        await ShootAsync("services-loading", settle: false);
        await retry;
        await UntilAsync("the service list", () => services.Rows.Count > 0 && !services.IsBusy);
        await ShootAsync("services");

        // The categories as the web's tiles (ADR 0119): Hair with its second row and its subcategories under headings,
        // then one subcategory.
        services.SelectChip(services.Chips.First(c => c.Category is not null));
        await UntilAsync("the second row", () => services.HasSubchips);
        await ShootAsync("services-category");
        services.SelectChip(services.Subchips[1]);
        await ShootAsync("services-subcategory");
        services.ClearFilters();

        // "blow": the counts follow the search, and Nails, with nothing, stays pale (ADR 0114).
        services.SearchText = "blow";
        await ShootAsync("services-search");
        services.SearchText = "henna";
        await UntilAsync("no match", () => services.HasNoMatch);
        await ShootAsync("services-no-match");
        services.ClearFilters();

        var colour = services.Rows.First(r => r.IsGroup);
        await services.TapRowAsync(colour);
        await ShootAsync("services-options");
        await services.TapRowAsync(colour);

        var cut = services.Rows.First(r => r.OnlyOption?.ServiceId == DemoBookingApi.Cut.Id);
        // The description of a service with a picture: the sheet shows the picture larger, as the web's does.
        var manicure = services.Rows.First(r => r.OnlyOption?.ServiceId == DemoBookingApi.Manicure.Id);
        var servicesPage = (ServicesPage)Shell.Current!.CurrentPage;
        await servicesPage.ShowDescriptionAsync(manicure);
        await ShootAsync("services-description");
        await servicesPage.HideDescriptionAsync();

        // Who with: faces, no prices (ADR 0104).
        await services.ChooseServiceAsync(cut.OnlyOption!);
        await UntilAsync("the staff step", () => Shell.Current?.CurrentPage is StaffPage && !staff.IsBusy && staff.Choices.Count > 1);
        await ShootAsync("staff");

        // The time, with Chloe, who charges more.
        await staff.ChooseAsync(staff.Choices.First(c => c.Name.StartsWith("Chloe", StringComparison.Ordinal)));
        await UntilTimeAsync(time);
        await ShootAsync("time");

        // Continue before a time is chosen: the message at the top says what is missing.
        await time.ContinueAsync();
        await UntilAsync("the message", () => time.Message is not null);
        await ShootAsync("time-too-early");
        time.DismissMessageCommand.Execute(null);

        var closed = time.Days.First(d => !d.HasTimes);
        var picking = time.PickDayAsync(closed);
        await Task.Delay(InFlight);
        await ShootAsync("time-loading", settle: false);
        await picking;
        await UntilTimeAsync(time);
        await ShootAsync("time-closed-day");

        await time.PickDayAsync(time.Days.First(d => d.HasTimes));
        await UntilTimeAsync(time);
        await time.PickTimeAsync(time.Times[Math.Min(2, time.Times.Count - 1)]);
        await UntilTimeAsync(time);
        await UntilAsync("a chosen time", () => time.CanContinue);
        await ShootAsync("time-chosen");

        time.OpenStaffChoice(time.Cards[0]);
        await ShootAsync("time-who-with");
        time.CloseStaffChoice();
        await Task.Delay(Settle);

        // Adding a second service, and straight back: only when the app is built to offer it (off as shipped).
        if (SeveralServices)
        {
            await time.AddServiceAsync();
            await UntilAsync("the list that adds", () => Shell.Current?.CurrentPage is ServicesPage && services.IsAdding && services.Rows.Count > 0);
            await ShootAsync("add-service");
            await services.BackToBookingAsync();
            await UntilTimeAsync(time);
            await UntilAsync("the time page again", () => Shell.Current?.CurrentPage is TimePage && time.CanContinue);
        }
        else if (time.ShowAddService)
        {
            throw new InvalidOperationException("Add another service is offered with several services switched off.");
        }

        // Your details: empty, with what is missing, filled in, and on its way.
        await time.ContinueAsync();
        await UntilAsync("the details", () => Shell.Current?.CurrentPage is DetailsPage && !details.IsBusy && !string.IsNullOrEmpty(details.ConsentWording));
        await ShootAsync("details");

        await details.SubmitAsync();
        await UntilAsync("the field errors", () => details.FirstNameError is not null);
        await ShootAsync("details-errors");

        details.FirstName = "Jane";
        details.LastName = "Smith";
        details.Phone = "07700 900123";
        details.Email = "jane.smith@example.com";
        details.MarketingConsent = true;
        await ShootAsync("details-filled");
        await ScrollToEndAsync();
        await ShootAsync("details-filled-end");

        var submit = details.SubmitAsync();
        await Task.Delay(InFlight);
        await ShootAsync("details-sending", settle: false);
        await submit;

        // The code: empty, wrong, right.
        await UntilAsync("the code", () => Shell.Current?.CurrentPage is CodePage && !code.IsBusy);
        await ShootAsync("code");

        code.Code = "111111";
        await code.VerifyAsync();
        await UntilAsync("the wrong code", () => code.CodeError is not null);
        await ShootAsync("code-wrong");

        // Send again: ready once the minute is over, on its way, sent, and the hour's last code. Named after the picture
        // before them, so the numbers of the others stay.
        ShotApi.ShotClock.Instance.Skip(TimeSpan.FromMinutes(1));
        await UntilAsync("Send again", () => code.CanSendAgain);
        await ShootAsync("code-again-ready", number: "23a");
        var again = code.SendAgainAsync();
        await Task.Delay(InFlight);
        await ShootAsync("code-again-sending", settle: false, number: "23b");
        await again;
        await UntilAsync("the new code", () => code.AgainMessage is not null);
        await ShootAsync("code-again-sent", number: "23c");
        ShotApi.ShotClock.Instance.Skip(TimeSpan.FromMinutes(1));
        await UntilAsync("Send again once more", () => code.CanSendAgain);
        await code.SendAgainAsync();
        await UntilAsync("the last code", () => !code.OffersAgain);
        await ShootAsync("code-again-last", number: "23d");

        code.Code = DemoBookingApi.RightCode;
        await code.VerifyAsync();
        await UntilAsync("the confirmation", () => Shell.Current?.CurrentPage is DonePage && done.HasVisit && !done.IsBusy);
        await ShootAsync("done");

        return _count;
    }

    private T Get<T>()
        where T : notnull
    {
        return _services.GetRequiredService<T>();
    }

    private static Task UntilTimeAsync(TimeScreen time)
    {
        return UntilAsync("the times", () => Shell.Current?.CurrentPage is TimePage && time.HasAnswer && !time.IsBusy);
    }

    private static async Task UntilAsync(string what, Func<bool> ready)
    {
        var limit = DateTime.UtcNow + StepLimit;
        while (!ready())
        {
            if (DateTime.UtcNow > limit)
            {
                throw new TimeoutException($"Waited more than {StepLimit.TotalSeconds} s for {what}.");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>
    /// The window was asked for the phone's size, frame and title bar included; grow it by what they take, so the page
    /// itself is the phone's size.
    /// </summary>
    private async Task FitWindowAsync()
    {
        var page = CurrentPage();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (page.Width <= 0 || page.Height <= 0)
            {
                await Task.Delay(200);
                continue;
            }

            var wider = ShotRun.PhoneWidth - page.Width;
            var taller = ShotRun.PhoneHeight - page.Height;
            if (Math.Abs(wider) < 1 && Math.Abs(taller) < 1)
            {
                break;
            }

            window.Width += wider;
            window.Height += taller;
            await Task.Delay(400);
        }

        ShotRun.Log($"Page {page.Width:0} x {page.Height:0} in a window of {window.Width:0} x {window.Height:0}.");
    }

    /// <summary>
    /// The page's own scrolling area, moved to its end: the part of a long form below the first screen. WinUI never
    /// finishes a scroll that has nowhere to go, so a scroll with nothing to move is skipped and any other is given a
    /// moment, not waited for.
    /// </summary>
    private static async Task ScrollToEndAsync()
    {
        var page = CurrentPage();
        var scroller = Descendants(page).OfType<ScrollView>().FirstOrDefault(s => s.Orientation == ScrollOrientation.Vertical && s.IsVisible)
            ?? throw new InvalidOperationException($"{page.GetType().Name} has no scrolling area.");
        var end = scroller.ContentSize.Height - scroller.Height;
        if (end > 1)
        {
            await Task.WhenAny(scroller.ScrollToAsync(0, end, animated: false), Task.Delay(1500));
        }
    }

    private static Page CurrentPage()
    {
        return Shell.Current?.CurrentPage ?? throw new InvalidOperationException("No page is shown.");
    }

    private static IEnumerable<Element> Descendants(Element element)
    {
        foreach (var child in ((IVisualTreeElement)element).GetVisualChildren().OfType<Element>())
        {
            yield return child;
            foreach (var below in Descendants(child))
            {
                yield return below;
            }
        }
    }

    private async Task ShootAsync(string name, bool settle = true, string? number = null)
    {
        if (settle)
        {
            await Task.Delay(Settle);
        }

        var picture = await CurrentPage().CaptureAsync() ?? throw new InvalidOperationException($"Nothing was captured for {name}.");
        if (number is null)
        {
            _count++;
        }

        var file = Path.Combine(_severalServicesFolder ?? folder, $"{number ?? _count.ToString("00", System.Globalization.CultureInfo.InvariantCulture)}-{name}.png");
        await using (var png = await picture.OpenReadAsync(ScreenshotFormat.Png))
        await using (var target = File.Create(file))
        {
            await WriteAtPhoneSizeAsync(png, target);
        }

        ShotRun.Log($"Saved {Path.GetFileName(file)} (captured at {picture.Width} x {picture.Height}).");
    }

    /// <summary>
    /// The capture is in the desk's pixels (585 wide at 150 %); the picture is kept at the phone's own 390, like the
    /// web's phone screenshots, and half the bytes. Windows' own imaging does it: no package.
    /// </summary>
    private static async Task WriteAtPhoneSizeAsync(Stream png, Stream target)
    {
#if WINDOWS
        using var source = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var writer = System.IO.WindowsRuntimeStreamExtensions.AsStreamForWrite(source);
        await png.CopyToAsync(writer);
        await writer.FlushAsync();
        source.Seek(0);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(source);
        if (decoder.PixelWidth > ShotRun.PhoneWidth)
        {
            using var scaled = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateForTranscodingAsync(scaled, decoder);
            encoder.BitmapTransform.ScaledWidth = (uint)ShotRun.PhoneWidth;
            encoder.BitmapTransform.ScaledHeight = (uint)Math.Round(decoder.PixelHeight * ShotRun.PhoneWidth / decoder.PixelWidth);
            encoder.BitmapTransform.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant;
            await encoder.FlushAsync();
            scaled.Seek(0);
            await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(scaled).CopyToAsync(target);
            return;
        }

        source.Seek(0);
        await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(source).CopyToAsync(target);
#else
        await png.CopyToAsync(target);
#endif
    }
}