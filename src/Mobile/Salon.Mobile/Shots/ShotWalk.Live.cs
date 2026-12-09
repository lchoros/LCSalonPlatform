using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Screens.Code;
using Salon.Mobile.Core.Screens.Details;
using Salon.Mobile.Core.Screens.Done;
using Salon.Mobile.Core.Screens.Services;
using Salon.Mobile.Core.Screens.Staff;
using Salon.Mobile.Core.Screens.Time;
using Salon.Mobile.Screens;

namespace Salon.Mobile.Shots;

/// <summary>
/// The live walk (<c>--shots &lt;folder&gt; --live</c>, ADR 0118): one booking on the salon at the app's BaseAddress, a
/// local web host in Development with the seeded demo salon, through the same screen models as the demo walk. It
/// pictures what the real answers hold (the categories, long names, a group, a description, the staff step where there
/// is one, a day without times where there is one) and goes as far as it honestly can: to the done screen when the
/// texted code can be read from Mailpit or from the host's log (<c>--sms-log</c>), to the code screen otherwise. The
/// details are made up: a name, an Ofcom drama number (07700 900xxx) and an example.com address.
/// </summary>
internal sealed partial class ShotWalk
{
    /// <summary>Mailpit's API on the desk (docs/mobile/RUNNING.md): the host mirrors every text there.</summary>
    private static readonly Uri MailpitMessages = new("http://localhost:8025/api/v1/messages?limit=20");

    /// <summary>How long the texted code is looked for after Send code.</summary>
    private static readonly TimeSpan CodeLimit = TimeSpan.FromSeconds(15);

    /// <summary>The most category chips pictured one by one.</summary>
    private const int CategoryShots = 4;

    /// <summary>The most windows of days paged through for a free time.</summary>
    private const int WindowsToTry = 4;

    public async Task<int> RunLiveAsync()
    {
        var options = Get<SalonAppOptions>();
        ShotRun.Log($"Live: walking {options.BaseAddress}.");
        var services = Get<ServicesScreen>();
        var staff = Get<StaffScreen>();
        var time = Get<TimeScreen>();
        var details = Get<DetailsScreen>();
        var code = Get<CodeScreen>();
        var done = Get<DoneScreen>();

        // The service list as the salon sends it.
        await UntilAsync("the service list", () => Shell.Current?.CurrentPage is ServicesPage && !services.IsBusy && (services.Rows.Count > 0 || services.HasError || services.IsEmpty));
        await FitWindowAsync();
        await ShootAsync("services");
        if (services.HasError || services.IsEmpty)
        {
            ShotRun.Log($"Live: the list did not come: {services.ErrorMessage ?? "the salon offers nothing"}. Stopped at the service list.");
            return _count;
        }

        ShotRun.Log($"Live: {services.Rows.Count} rows, {services.Rows.Count(r => r.IsGroup)} groups, chips: {string.Join(", ", services.Chips.Select(c => c.Label))}.");
        await ScrollToEndAsync();
        await ShootAsync("services-end");

        ShotRun.Log($"Live: {services.Rows.Count(r => r.PhotoUrl is not null)} rows with a picture.");
        var subcategoryShot = false;
        foreach (var chip in services.Chips.Where(c => c.Category is not null).Take(CategoryShots).ToList())
        {
            services.SelectChip(chip);
            await ScrollToTopAsync();
            await ShootAsync("services-category");

            // A category with subcategories (ADR 0119): its second row, then the first subcategory alone, once.
            if (!subcategoryShot && services.Subchips.Count > 1)
            {
                ShotRun.Log($"Live: {chip.Label} has a second row: {string.Join(", ", services.Subchips.Select(c => $"{c.Label} ({c.Count})"))}.");
                services.SelectChip(services.Subchips[1]);
                await ScrollToTopAsync();
                await ShootAsync("services-subcategory");
                subcategoryShot = true;
            }
        }

        services.ClearFilters();
        await ScrollToTopAsync();

        if (services.Rows.FirstOrDefault(r => r.IsGroup) is { } group)
        {
            await services.TapRowAsync(group);
            await ScrollToAsync(group);
            await ShootAsync("services-options");
            await services.TapRowAsync(group);
            await ScrollToTopAsync();
        }

        var servicesPage = (ServicesPage)Shell.Current!.CurrentPage;
        if (services.Rows.FirstOrDefault(r => !r.IsGroup && !string.IsNullOrWhiteSpace(r.Description)) is { } described)
        {
            await servicesPage.ShowDescriptionAsync(described);
            await ShootAsync("services-description");
            await servicesPage.HideDescriptionAsync();
        }

        // A service the client chooses who with for, where the salon has one; the first single service otherwise.
        var option = services.Rows.Where(r => !r.IsGroup).Select(r => r.OnlyOption!).First();
        ShotRun.Log($"Live: booking \"{option.Name}\".");
        await services.ChooseServiceAsync(option);
        await UntilAsync("the staff step or the time", () =>
            (Shell.Current?.CurrentPage is StaffPage && !staff.IsBusy && (staff.Choices.Count > 0 || staff.HasError))
            || (Shell.Current?.CurrentPage is TimePage && time.HasAnswer && !time.IsBusy));
        if (Shell.Current?.CurrentPage is StaffPage)
        {
            await ShootAsync("staff");
            if (staff.HasError)
            {
                ShotRun.Log($"Live: the staff step failed: {staff.ErrorMessage}. Stopped there.");
                return _count;
            }

            var person = staff.Choices.FirstOrDefault(c => !c.IsAnyone) ?? staff.Choices[0];
            ShotRun.Log($"Live: {staff.Choices.Count} choices; choosing {person.Name}.");
            await staff.ChooseAsync(person);
        }
        else
        {
            ShotRun.Log("Live: no staff step (one person or nobody to choose from).");
        }

        // The time: the first answer, a day without times if the window has one, then a time.
        await UntilTimeAsync(time);
        await ShootAsync("time");
        if (time.HasError)
        {
            ShotRun.Log($"Live: the time page failed: {time.ErrorMessage}. Stopped there.");
            return _count;
        }

        if (time.Days.FirstOrDefault(d => !d.HasTimes) is { } closed)
        {
            await time.PickDayAsync(closed);
            await UntilTimeAsync(time);
            await ShootAsync("time-no-times");
        }

        for (var window = 0; window < WindowsToTry && !time.Days.Any(d => d.HasTimes); window++)
        {
            if (!time.CanGoLater)
            {
                break;
            }

            await time.LaterAsync();
            await UntilTimeAsync(time);
        }

        if (time.Days.FirstOrDefault(d => d.HasTimes) is not { } open)
        {
            await ShootAsync("time-nothing-free");
            ShotRun.Log("Live: no free time in the windows tried. Stopped at the time page.");
            return _count;
        }

        await time.PickDayAsync(open);
        await UntilTimeAsync(time);
        await time.PickTimeAsync(time.Times[Math.Min(2, time.Times.Count - 1)]);
        await UntilTimeAsync(time);
        if (time.Cards.FirstOrDefault(c => c.StaffRequired) is { } owed)
        {
            // "Anyone" was not answered on a staff step (there was none): answer it on the card.
            time.OpenStaffChoice(owed);
            await ShootAsync("time-who-with");
            await time.ChooseStaffAsync(time.StaffSheet!.Options[0]);
            await UntilTimeAsync(time);
        }

        await UntilAsync("a chosen time", () => time.CanContinue || time.Message is not null);
        await ShootAsync("time-chosen");
        if (!time.CanContinue)
        {
            ShotRun.Log($"Live: Continue not allowed: {time.Message}. Stopped at the time page.");
            return _count;
        }

        // Your details: made up, never a real person's.
        await time.ContinueAsync();
        await UntilAsync("the details", () => Shell.Current?.CurrentPage is DetailsPage && !details.IsBusy && (details.HasError || !string.IsNullOrEmpty(details.ConsentWording)));
        await ShootAsync("details");
        if (details.HasError)
        {
            ShotRun.Log($"Live: the terms did not come: {details.ErrorMessage}. Stopped at the details.");
            return _count;
        }

        var number = Random.Shared.Next(0, 1000).ToString("000", CultureInfo.InvariantCulture);
        details.FirstName = "Jane";
        details.LastName = "Smith";
        details.Phone = "07700 900" + number;
        details.Email = "jane.smith@example.com";
        await ScrollToEndAsync();
        await ShootAsync("details-filled-end");

        var sent = DateTimeOffset.UtcNow;
        await details.SubmitAsync();
        await UntilAsync("the code or a refusal", () => Shell.Current?.CurrentPage is CodePage or DonePage || details.Message is not null || details.PhoneError is not null || details.FirstNameError is not null || details.EmailError is not null);
        if (Shell.Current?.CurrentPage is DetailsPage)
        {
            await ShootAsync("details-refused");
            ShotRun.Log($"Live: the details were refused: {details.Message ?? details.PhoneError ?? details.FirstNameError ?? details.EmailError}. Stopped at the details.");
            return _count;
        }

        if (Shell.Current?.CurrentPage is CodePage)
        {
            await UntilAsync("the code page", () => !code.IsBusy);
            await ShootAsync("code");
            var texted = await ReadCodeAsync("+447700900" + number, sent);
            if (texted is null)
            {
                ShotRun.Log("Live: the code could not be read from Mailpit or the host's log. Stopped at the code screen.");
                return _count;
            }

            ShotRun.Log("Live: the code was read; confirming.");
            code.Code = texted;
            await code.VerifyAsync();
        }

        await UntilAsync("the confirmation", () => (Shell.Current?.CurrentPage is DonePage && !done.IsBusy && (done.HasVisit || done.HasError)) || code.CodeError is not null || code.Message is not null);
        await ShootAsync("done");
        ShotRun.Log(done.HasVisit ? $"Live: booked {done.ServiceName} with {done.StaffName}, {done.WhenText}." : $"Live: not booked: {done.ErrorMessage ?? code.CodeError ?? code.Message}.");
        return _count;
    }

    /// <summary>The code texted to this number since Send code: from Mailpit, else from the host's log; null when neither has it.</summary>
    private static async Task<string?> ReadCodeAsync(string e164, DateTimeOffset since)
    {
        var limit = DateTime.UtcNow + CodeLimit;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        while (DateTime.UtcNow < limit)
        {
            if (await FromMailpitAsync(http, e164, since) is { } mailed)
            {
                ShotRun.Log("Live: the code came from Mailpit.");
                return mailed;
            }

            if (FromLog(e164) is { } logged)
            {
                ShotRun.Log("Live: the code came from the host's log.");
                return logged;
            }

            await Task.Delay(500);
        }

        return null;
    }

    private static async Task<string?> FromMailpitAsync(HttpClient http, string e164, DateTimeOffset since)
    {
        try
        {
            await using var stream = await http.GetStreamAsync(MailpitMessages);
            using var json = await JsonDocument.ParseAsync(stream);
            if (!json.RootElement.TryGetProperty("messages", out var messages))
            {
                return null;
            }

            foreach (var message in messages.EnumerateArray())
            {
                var subject = message.TryGetProperty("Subject", out var s) ? s.GetString() : null;
                var created = message.TryGetProperty("Created", out var c) && c.TryGetDateTimeOffset(out var at) ? at : DateTimeOffset.MinValue;
                var snippet = message.TryGetProperty("Snippet", out var t) ? t.GetString() : null;
                if (string.Equals(subject, "SMS to " + e164, StringComparison.Ordinal) && created >= since.AddSeconds(-5) && snippet is not null && SixDigits().Match(snippet) is { Success: true } found)
                {
                    return found.Value;
                }
            }
        }
        catch (HttpRequestException)
        {
            // Mailpit is not running: the log may have it.
        }
        catch (TaskCanceledException)
        {
        }
        catch (JsonException)
        {
        }

        return null;
    }

    /// <summary>The last "SMS to +44...: ... 123456 ..." line for this number in the host's log (LogSmsProvider).</summary>
    private static string? FromLog(string e164)
    {
        if (ShotRun.SmsLog is not { } file || !File.Exists(file))
        {
            return null;
        }

        string text;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
        {
            text = reader.ReadToEnd();
        }

        var prefix = "SMS to " + e164 + ": ";
        var at = text.LastIndexOf(prefix, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        var end = text.IndexOfAny(['\r', '\n'], at);
        var line = end < 0 ? text[at..] : text[at..end];
        return SixDigits().Match(line[prefix.Length..]) is { Success: true } found ? found.Value : null;
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();

    private static Task ScrollToTopAsync()
    {
        return ScrollAsync(_ => 0);
    }

    /// <summary>The page's list moved so that this row's options are in view.</summary>
    private static Task ScrollToAsync(ServiceRow row)
    {
        return ScrollAsync(scroller =>
        {
            var element = Descendants(scroller).OfType<VisualElement>().FirstOrDefault(e => ReferenceEquals(e.BindingContext, row));
            return element is null ? 0 : Math.Max(0, element.Y - 8);
        });
    }

    private static async Task ScrollAsync(Func<ScrollView, double> where)
    {
        var page = CurrentPage();
        var scroller = Descendants(page).OfType<ScrollView>().FirstOrDefault(s => s.Orientation == ScrollOrientation.Vertical && s.IsVisible);
        if (scroller is null)
        {
            return;
        }

        var y = Math.Min(where(scroller), Math.Max(0, scroller.ContentSize.Height - scroller.Height));
        if (Math.Abs(scroller.ScrollY - y) > 1)
        {
            await Task.WhenAny(scroller.ScrollToAsync(0, y, animated: false), Task.Delay(1500));
        }
    }
}