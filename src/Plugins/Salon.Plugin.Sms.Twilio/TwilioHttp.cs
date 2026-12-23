namespace Salon.Plugin.Sms.Twilio;

/// <summary>
/// The one HTTP client the plugin talks to Twilio with, for the life of the app. Pooled connections are renewed every
/// few minutes so a change in Twilio's addresses is picked up; a client waiting on the page for their code is not kept
/// longer than <see cref="Timeout"/>. Tests hand in a handler that stands in for Twilio.
/// </summary>
public sealed class TwilioHttp : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public TwilioHttp()
        : this(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
    }

    public TwilioHttp(HttpMessageHandler handler)
    {
        Client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout };
    }

    public HttpClient Client { get; }

    public void Dispose() => Client.Dispose();
}