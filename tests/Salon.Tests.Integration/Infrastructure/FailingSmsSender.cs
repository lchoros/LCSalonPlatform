using Salon.Core.Messaging;

namespace Salon.Tests.Integration.Infrastructure;

/// <summary>
/// A text provider that is down for a moment (ADR 0120): the first <paramref name="failures"/> texts throw, as the Log
/// provider does when its mail server refuses the copy; every text after that reaches <paramref name="phone"/>, the
/// recording sender a test reads its codes from.
/// </summary>
public sealed class FailingSmsSender(RecordingSmsSender phone, int failures) : ISmsSender
{
    private int _left = failures;

    public string SystemName => phone.SystemName;

    public string DisplayNameKey => phone.DisplayNameKey;

    public Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Decrement(ref _left) >= 0)
        {
            throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused);
        }

        return phone.SendAsync(message, cancellationToken);
    }
}