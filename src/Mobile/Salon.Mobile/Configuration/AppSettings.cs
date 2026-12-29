using System.Reflection;
using System.Text.Json;
using Salon.Mobile.Core.Api;

namespace Salon.Mobile.Configuration;

/// <summary>
/// What the app is told when it is built (ADR 0097): which salon's host it books with, whether it runs on the
/// made-up salon in Demo/ instead (docs/mobile/RUNNING.md), and whether a visit may hold several services (ADR 0115).
/// No secrets live here.
/// </summary>
/// <param name="Salon">The Core's options: the salon's host, where /api/v1/booking answers, and the several-services switch.</param>
/// <param name="Demo">Answer every call from memory (SampleBookingApi); no server is asked.</param>
internal sealed record AppSettings(SalonAppOptions Salon, bool Demo)
{
    private const string Settings = "Salon.Mobile.appsettings.json";
    private const string LocalSettings = "Salon.Mobile.appsettings.Local.json";
    private const string BaseAddressKey = "BaseAddress";
    private const string DemoKey = "Demo";
    private const string SeveralServicesKey = "SeveralServices";
    private const string DemoArgument = "--demo";
    private const string DemoVariable = "SALON_DEMO";
    private const string SeveralServicesArgument = "--several-services";

    /// <summary>
    /// Reads the embedded appsettings.json, then, in Debug builds where one was present at build time, the git-ignored
    /// appsettings.Local.json over it. In Debug, a <c>--demo</c> argument or <c>SALON_DEMO=1</c> in the environment also
    /// turns the demo on, and <c>--several-services</c> turns several services in one visit on. Plain System.Text.Json:
    /// no configuration package for three values.
    /// </summary>
    public static AppSettings Load(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var main = Read(assembly, Settings) ?? throw new InvalidOperationException($"{Settings} is not embedded.");
        var baseAddress = main.BaseAddress ?? throw new InvalidOperationException($"{Settings} has no {BaseAddressKey}.");
        var demo = main.Demo ?? false;
        var severalServices = main.SeveralServices ?? false;
#if DEBUG
        if (Read(assembly, LocalSettings) is { } local)
        {
            baseAddress = local.BaseAddress ?? baseAddress;
            demo = local.Demo ?? demo;
            severalServices = local.SeveralServices ?? severalServices;
        }

        demo = demo || AskedForDemo();
        severalServices = severalServices || HasArgument(SeveralServicesArgument);
#endif
        if (!Uri.TryCreate(baseAddress, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException($"{BaseAddressKey} \"{baseAddress}\" is not an absolute http(s) address.");
        }

        return new AppSettings(new SalonAppOptions { BaseAddress = uri, SeveralServices = severalServices }, demo);
    }

    private static Values? Read(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = json.RootElement;
        var baseAddress = root.TryGetProperty(BaseAddressKey, out var address) && address.ValueKind == JsonValueKind.String ? address.GetString() : null;
        return new Values(baseAddress, Flag(root, DemoKey), Flag(root, SeveralServicesKey));
    }

    private static bool? Flag(JsonElement root, string key)
    {
        return root.TryGetProperty(key, out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False ? flag.GetBoolean() : null;
    }

#if DEBUG
    /// <summary>With <c>--email-codes</c> the demo salon emails its codes instead of texting them (ADR 0149).</summary>
    public static bool DemoEmailsCodes => HasArgument("--email-codes");

    private static bool AskedForDemo()
    {
        var variable = Environment.GetEnvironmentVariable(DemoVariable);
        return HasArgument(DemoArgument)
            || string.Equals(variable, "1", StringComparison.Ordinal)
            || string.Equals(variable, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasArgument(string argument)
    {
        return Environment.GetCommandLineArgs().Any(a => string.Equals(a, argument, StringComparison.OrdinalIgnoreCase));
    }
#endif

    /// <summary>What one settings file says; null where it says nothing.</summary>
    private sealed record Values(string? BaseAddress, bool? Demo, bool? SeveralServices);
}