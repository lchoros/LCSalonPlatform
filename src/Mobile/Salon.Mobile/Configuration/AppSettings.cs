using System.Reflection;
using System.Text.Json;
using Salon.Mobile.Core.Api;

namespace Salon.Mobile.Configuration;

/// <summary>
/// What the app is told when it is built (ADR 0097): which salon's host it books with, and whether it runs on the
/// made-up salon in Demo/ instead (docs/mobile/RUNNING.md). No secrets live here.
/// </summary>
/// <param name="Salon">The Core's options: the salon's host, where /api/v1/booking answers.</param>
/// <param name="Demo">Answer every call from memory (SampleBookingApi); no server is asked.</param>
internal sealed record AppSettings(SalonAppOptions Salon, bool Demo)
{
    private const string Settings = "Salon.Mobile.appsettings.json";
    private const string LocalSettings = "Salon.Mobile.appsettings.Local.json";
    private const string BaseAddressKey = "BaseAddress";
    private const string DemoKey = "Demo";
    private const string DemoArgument = "--demo";
    private const string DemoVariable = "SALON_DEMO";

    /// <summary>
    /// Reads the embedded appsettings.json, then, in Debug builds where one was present at build time, the git-ignored
    /// appsettings.Local.json over it. In Debug, a <c>--demo</c> argument or <c>SALON_DEMO=1</c> in the environment also
    /// turns the demo on. Plain System.Text.Json: no configuration package for two values.
    /// </summary>
    public static AppSettings Load(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var main = Read(assembly, Settings) ?? throw new InvalidOperationException($"{Settings} is not embedded.");
        var baseAddress = main.BaseAddress ?? throw new InvalidOperationException($"{Settings} has no {BaseAddressKey}.");
        var demo = main.Demo ?? false;
#if DEBUG
        if (Read(assembly, LocalSettings) is { } local)
        {
            baseAddress = local.BaseAddress ?? baseAddress;
            demo = local.Demo ?? demo;
        }

        demo = demo || AskedForDemo();
#endif
        if (!Uri.TryCreate(baseAddress, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException($"{BaseAddressKey} \"{baseAddress}\" is not an absolute http(s) address.");
        }

        return new AppSettings(new SalonAppOptions { BaseAddress = ForThisDevice(uri) }, demo);
    }

    private static (string? BaseAddress, bool? Demo)? Read(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = json.RootElement;
        var baseAddress = root.TryGetProperty(BaseAddressKey, out var address) && address.ValueKind == JsonValueKind.String ? address.GetString() : null;
        bool? demo = root.TryGetProperty(DemoKey, out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False ? flag.GetBoolean() : null;
        return (baseAddress, demo);
    }

#if DEBUG
    private static bool AskedForDemo()
    {
        var variable = Environment.GetEnvironmentVariable(DemoVariable);
        return Environment.GetCommandLineArgs().Any(a => string.Equals(a, DemoArgument, StringComparison.OrdinalIgnoreCase))
            || string.Equals(variable, "1", StringComparison.Ordinal)
            || string.Equals(variable, "true", StringComparison.OrdinalIgnoreCase);
    }
#endif

    /// <summary>The Android emulator reaches the desk it runs on as 10.0.2.2, not localhost.</summary>
    private static Uri ForThisDevice(Uri uri)
    {
#if DEBUG && ANDROID
        if (uri.IsLoopback)
        {
            return new UriBuilder(uri) { Host = "10.0.2.2" }.Uri;
        }
#endif
        return uri;
    }
}