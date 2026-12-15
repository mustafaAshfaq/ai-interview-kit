using InterviewKit.Bff;

namespace InterviewKit.Bff.Tests;

public sealed class InterviewTimerTests
{
    [Fact]
    public void RunningTimerUsesElapsedServerTimeAndStopsAtZero()
    {
        var startedAt = DateTimeOffset.Parse("2026-12-15T12:00:00Z");

        var elapsed = InterviewTimer.Calculate(30, startedAt, startedAt.AddSeconds(12));
        var expired = InterviewTimer.Calculate(30, startedAt, startedAt.AddSeconds(45));

        Assert.Equal(18, elapsed.RemainingSeconds);
        Assert.True(elapsed.TimerRunning);
        Assert.Equal(0, expired.RemainingSeconds);
        Assert.False(expired.TimerRunning);
    }

    [Fact]
    public void PausedTimerAndClockBeforeStartDoNotSubtractTime()
    {
        var startedAt = DateTimeOffset.Parse("2026-12-15T12:00:00Z");

        var paused = InterviewTimer.Calculate(30, null, startedAt.AddHours(1));
        var clockSkew = InterviewTimer.Calculate(30, startedAt, startedAt.AddSeconds(-5));

        Assert.Equal(30, paused.RemainingSeconds);
        Assert.False(paused.TimerRunning);
        Assert.Equal(30, clockSkew.RemainingSeconds);
        Assert.True(clockSkew.TimerRunning);
    }
}
