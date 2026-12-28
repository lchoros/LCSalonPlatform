using System.Diagnostics;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Configuration;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Demo;

namespace Salon.Mobile.Shots;

/// <summary>
/// The demo salon as a picture run sees it: always the same morning (<see cref="ShotClock"/>), so the pictures do not
/// change with the day they are taken, and the first service list "offline", so the screen that says so and offers
/// Try again is pictured too. Every other call is the demo's own answer; with <c>--colour</c>, the salon in it names
/// that button colour.
/// </summary>
internal sealed class ShotApi(DemoBookingApi demo) : IBookingApi
{
    private int _servicesAsked;

    public static ShotApi Create()
    {
        return new ShotApi(new DemoBookingApi(ShotClock.Instance, ShotRun.Latency, AppSettings.DemoEmailsCodes));
    }

    public async Task<ApiResult<ServiceList>> GetServicesAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _servicesAsked) == 1)
        {
            await Task.Delay(ShotRun.Latency, cancellationToken).ConfigureAwait(false);
            return ApiResult.Offline<ServiceList>();
        }

        var answer = await demo.GetServicesAsync(cancellationToken).ConfigureAwait(false);

        // --colour: the demo salon has picked another button colour (ADR 0122); the default set stays in the purple.
        return ShotRun.Colour is { } colour && answer.IsOk
            ? ApiResult.Ok(answer.Value with { Salon = answer.Value.Salon with { ButtonColour = colour } })
            : answer;
    }

    public Task<ApiResult<Availability>> GetAvailabilityAsync(AvailabilityRequest request, CancellationToken cancellationToken = default)
    {
        return demo.GetAvailabilityAsync(request, cancellationToken);
    }

    public Task<ApiResult<BookingTerms>> GetTermsAsync(CancellationToken cancellationToken = default)
    {
        return demo.GetTermsAsync(cancellationToken);
    }

    public Task<ApiResult<StartBookingResponse>> StartAsync(StartBookingRequest request, CancellationToken cancellationToken = default)
    {
        return demo.StartAsync(request, cancellationToken);
    }

    public Task<ApiResult<VerifyResponse>> VerifyAsync(Guid verificationId, VerifyRequest request, CancellationToken cancellationToken = default)
    {
        return demo.VerifyAsync(verificationId, request, cancellationToken);
    }

    public Task<ApiResult<SendAgainResponse>> SendAgainAsync(Guid verificationId, CancellationToken cancellationToken = default)
    {
        return demo.SendAgainAsync(verificationId, cancellationToken);
    }

    public Task<ApiResult<BookedVisit>> GetVisitAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        return demo.GetVisitAsync(appointmentId, cancellationToken);
    }

    /// <summary>
    /// A Tuesday morning in January, London time, running on from the moment the app started. The app's screens read it too,
    /// so the walk can skip the minute "Send again" rests (ADR 0172).
    /// </summary>
    public sealed class ShotClock : TimeProvider
    {
        public static ShotClock Instance { get; } = new();

        private static readonly DateTimeOffset Morning = new(2027, 1, 12, 7, 30, 0, TimeSpan.Zero);
        private readonly Stopwatch _since = Stopwatch.StartNew();
        private TimeSpan _skipped;

        public void Skip(TimeSpan time)
        {
            _skipped += time;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return Morning + _since.Elapsed + _skipped;
        }
    }
}