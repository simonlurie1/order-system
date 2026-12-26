namespace AuthService.Tests;

/// <summary>A clock the test can move forward, instead of waiting.</summary>
public sealed class TestClock : TimeProvider
{
    // Whole seconds, because token times have no fractions.
    private DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan time) => _now += time;
}
