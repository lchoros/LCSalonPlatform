namespace Salon.Mobile.Configuration;

/// <summary>
/// For a dev host on the desk (used by Debug builds only, docs/mobile/RUNNING.md): the web host finds the salon by the host
/// name ("studio-20.localhost"), which a phone's resolver does not know and the Android emulator reaches only as
/// 10.0.2.2. This connects to the desk's loopback (<see cref="Loopback"/>) and sends the salon's own name in the Host
/// header, so the salon is found as it is from a browser on the desk. Only names under "localhost" are touched.
/// </summary>
internal sealed class LocalHostHandler : DelegatingHandler
{
    private const string LocalDomain = "localhost";

    public LocalHostHandler()
        : base(new SocketsHttpHandler())
    {
    }

    /// <summary>Where the desk is: 10.0.2.2 from the Android emulator, 127.0.0.1 from the desk itself.</summary>
    public static string Loopback =>
#if ANDROID
        "10.0.2.2";
#else
        "127.0.0.1";
#endif

    /// <summary>"localhost" or a name under it ("studio-20.localhost").</summary>
    public static bool IsLocal(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return string.Equals(address.Host, LocalDomain, StringComparison.OrdinalIgnoreCase)
            || address.Host.EndsWith("." + LocalDomain, StringComparison.OrdinalIgnoreCase);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is { } address && IsLocal(address))
        {
            request.Headers.Host = address.Authority;
            request.RequestUri = new UriBuilder(address) { Host = Loopback }.Uri;
        }

        return base.SendAsync(request, cancellationToken);
    }
}