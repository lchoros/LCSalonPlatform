using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

namespace Salon.Web.Framework.Identity;

/// <summary>
/// How many sign-up links one inbox is sent (ADR 0169), whoever asks and from wherever, so the page cannot be used to
/// flood somebody. Counted in this process's memory: a restart forgets it, and two servers would each count their own.
/// </summary>
public interface ISignUpEmailLimit
{
    /// <summary>Counts one link for the address; false when it had its share for now.</summary>
    bool TryTake(string email);
}

public sealed class SignUpEmailLimit : ISignUpEmailLimit, IDisposable
{
    public const int MaxLinksPerWindow = 3;

    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    /// <summary>New at every start, so what is in memory cannot be compared with a list of addresses.</summary>
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(
        hash => RateLimitPartition.GetFixedWindowLimiter(hash, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = MaxLinksPerWindow,
            Window = Window,
            QueueLimit = 0,
        }));

    public bool TryTake(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant())));
        using var lease = _limiter.AttemptAcquire(hash);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}