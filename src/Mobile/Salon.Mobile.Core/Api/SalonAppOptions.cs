namespace Salon.Mobile.Core.Api;

/// <summary>Where the app finds its salon: the salon's own host, fixed when the app is built (ADR 0097).</summary>
public sealed class SalonAppOptions
{
    /// <summary>The salon's host, e.g. https://studio.example.com/. The API answers under /api/v1/booking on it.</summary>
    public required Uri BaseAddress { get; init; }

    /// <summary>How long one call may take before the app treats the network as gone.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// May a visit hold more than one service: the app's own switch, off unless the app is built with it on (the owner,
    /// 2026-12-09, as on the web: the feature is kept, switched off). Off, the app offers one service a visit whatever the
    /// salon answers; on, it follows the salon (<c>SalonInfo.SeveralServices</c>, <c>MaxServices</c>).
    /// </summary>
    public bool SeveralServices { get; init; }
}