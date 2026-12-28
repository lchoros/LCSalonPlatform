namespace Salon.Tests.Mobile.Fakes;

/// <summary>A clock that moves only when a test moves it.</summary>
internal sealed class MovingClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow()
    {
        return _now;
    }

    public void Move(TimeSpan by)
    {
        _now += by;
    }
}