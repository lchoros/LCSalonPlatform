using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Salon.Core.Messaging;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>Replaces the Log SMS provider in the browser-test host so the test can read the verification code like a client reads their phone.</summary>
public sealed partial class RecordingSmsSender : ISmsSender
{
    private readonly ConcurrentQueue<SmsMessage> _messages = new();
    private int _failures;

    public string SystemName => "Sms.Recording";

    public string DisplayNameKey => "Plugins.Sms.Recording.DisplayName";

    public IReadOnlyList<SmsMessage> Messages => [.. _messages];

    /// <summary>The next <paramref name="count"/> texts throw, as a provider that is down for a moment does (ADR 0120).</summary>
    public void FailNext(int count = 1) => Interlocked.Exchange(ref _failures, count);

    public Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Volatile.Read(ref _failures) > 0 && Interlocked.Decrement(ref _failures) >= 0)
        {
            throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused);
        }

        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>The six digits in the most recent text to <paramref name="phoneE164"/>, or null.</summary>
    public string? LastCodeFor(string phoneE164)
    {
        var last = _messages.LastOrDefault(m => m.ToE164 == phoneE164);
        if (last is null)
        {
            return null;
        }

        var match = CodePattern().Match(last.Body);
        return match.Success ? match.Value : null;
    }

    [GeneratedRegex(@"(?<!\d)\d{6}(?!\d)")]
    private static partial Regex CodePattern();
}