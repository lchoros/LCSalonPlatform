using System.Diagnostics;
using System.Globalization;

namespace Salon.Mobile.Shots;

/// <summary>
/// Pictures of every screen without a human (ADR 0115): <c>Salon.Mobile.exe --shots &lt;folder&gt;</c> on Windows starts
/// the app on the demo salon in a phone-sized window, walks the whole booking through the screen models
/// (<see cref="ShotWalk"/>), saves a PNG of each screen and state into the folder and exits. Anything that throws, a
/// step that waits too long, or a run that takes too long ends the app with exit code 1 and a line in
/// <c>shots.log</c> in the folder, so a run never hangs. Debug builds only: none of this is in a Release build.
/// With <c>--live</c> it walks the salon at the app's BaseAddress instead (a local web host, ADR 0118), as far as the
/// real answers allow (<see cref="ShotWalk.RunLiveAsync"/>). A run is always light, whatever the desk is set to; with
/// <c>--dark</c> it is the phone set to dark (ADR 0127). Both combine with <c>--large-text</c>, <c>--colour</c> and
/// <c>--live</c>.
/// </summary>
internal static class ShotRun
{
    public const string Argument = "--shots";

    /// <summary>With <see cref="Argument"/>: walk the salon at BaseAddress (appsettings.Local.json) instead of the demo.</summary>
    public const string LiveArgument = "--live";

    /// <summary>With <see cref="LiveArgument"/>: the web host's log, to read the texted code from when Mailpit has none.</summary>
    public const string SmsLogArgument = "--sms-log";

    /// <summary>The phone the pictures are of, in logical units (an iPhone 12 to 15).</summary>
    public const double PhoneWidth = 390;

    public const double PhoneHeight = 844;

    private const string LogName = "shots.log";

    /// <summary>The whole walk; a watchdog on its own thread ends the app after this, even if the UI thread hangs. A live
    /// walk asks a real host, which is slower to answer the first time.</summary>
    private static TimeSpan WholeRun => TimeSpan.FromMinutes(IsLive ? 4 : 2);

    private static readonly Lock Gate = new();
    private static int _ended;
    private static Timer? _watchdog;

    /// <summary>The folder after <c>--shots</c>, or null when the app was started the usual way.</summary>
    public static string? Folder { get; } = ReadFolder(Environment.GetCommandLineArgs());

    public static bool IsOn => Folder is not null;

    /// <summary>A picture run against the real booking API at the app's BaseAddress (<c>--shots &lt;folder&gt; --live</c>).</summary>
    public static bool IsLive => IsOn && Environment.GetCommandLineArgs().Any(a => string.Equals(a, LiveArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>With <see cref="Argument"/>: the demo salon answers with this button colour ("sage"), for a set of pictures in it (ADR 0122).</summary>
    public const string ColourArgument = "--colour";

    /// <summary>With <see cref="Argument"/>: the phone set to dark (ADR 0127). Without it a run is light, whatever the desk says.</summary>
    public const string DarkArgument = "--dark";

    /// <summary>A picture run of the dark page (<c>--shots &lt;folder&gt; --dark</c>).</summary>
    public static bool IsDark => IsOn && Environment.GetCommandLineArgs().Any(a => string.Equals(a, DarkArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>The file after <c>--sms-log</c>, or null.</summary>
    public static string? SmsLog => ReadValue(Environment.GetCommandLineArgs(), SmsLogArgument);

    /// <summary>The colour after <c>--colour</c>, or null: the demo's own purple.</summary>
    public static string? Colour => ReadWord(Environment.GetCommandLineArgs(), ColourArgument);

    /// <summary>How long each answer of the demo takes in a run: long enough to catch the "on its way" states.</summary>
    public static TimeSpan Latency { get; } = TimeSpan.FromMilliseconds(900);

    /// <summary>Sizes the window like a phone and starts the walk once it is on screen.</summary>
    public static void Start(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, LogName), string.Empty);
        Log($"Started; pictures go to {Folder}{(IsDark ? ", on the dark page" : string.Empty)}.");
        _watchdog = new Timer(_ => Fail("the whole run", new TimeoutException($"The run took longer than {WholeRun.TotalMinutes} minutes.")), null, WholeRun, Timeout.InfiniteTimeSpan);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail("an unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Fail("an unobserved task", e.Exception);

        window.Width = PhoneWidth;
        window.Height = PhoneHeight;
        var started = false;
        window.Activated += (_, _) =>
        {
            if (started)
            {
                return;
            }

            started = true;
            window.Dispatcher.Dispatch(async () =>
            {
                try
                {
                    var walk = new ShotWalk(window, Folder);
                    var count = IsLive ? await walk.RunLiveAsync() : await walk.RunAsync();
                    End(0, $"Done: {count} pictures.");
                }
                catch (Exception ex)
                {
                    Fail("the walk", ex);
                }
            });
        };
    }

    public static void Log(string line)
    {
        if (Folder is null)
        {
            return;
        }

        lock (Gate)
        {
            var stamp = DateTimeOffset.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            File.AppendAllText(Path.Combine(Folder, LogName), $"{stamp} {line}{Environment.NewLine}");
        }
    }

    /// <summary>Writes what went wrong and ends the app with exit code 1. Safe from any thread, and only once.</summary>
    public static void Fail(string where, Exception? exception)
    {
        if (Folder is null)
        {
            return;
        }

        End(1, $"FAILED in {where}: {exception}");
    }

    private static void End(int exitCode, string line)
    {
        if (Interlocked.Exchange(ref _ended, 1) == 1)
        {
            return;
        }

        try
        {
            _watchdog?.Dispose();
            Log(line);
        }
        catch (IOException)
        {
            // The exit code still says it.
        }
        finally
        {
            Debug.WriteLine(line);
            Environment.Exit(exitCode);
        }
    }

    private static string? ReadFolder(string[] args)
    {
        return ReadValue(args, Argument);
    }

    /// <summary>The full path after an argument, or null.</summary>
    private static string? ReadValue(string[] args, string argument)
    {
        return ReadWord(args, argument) is { } value ? Path.GetFullPath(value) : null;
    }

    /// <summary>The word after an argument, as typed, or null.</summary>
    private static string? ReadWord(string[] args, string argument)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], argument, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}