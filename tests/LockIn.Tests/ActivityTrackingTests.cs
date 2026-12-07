using LockIn.Desktop.Tracking;

namespace LockIn.Tests;

public sealed class ActivityTrackingTests
{
    [Fact]
    public void IdleThresholdSplitsTheInterval()
    {
        ActivityEstimate result = ActivityEstimator.Estimate(Signals("editor", idleSeconds: 118), TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(2), result.ForApplication("editor"));
        Assert.Equal(TimeSpan.FromSeconds(3), result.IdleDuration);
    }

    [Fact]
    public void BackgroundVideoAndRecentInputShareOneInterval()
    {
        ActivityEstimate result = ActivityEstimator.Estimate(Signals("editor", idleSeconds: 13, playsVideo: true), TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(2), result.ForApplication("editor"));
        Assert.Equal(TimeSpan.FromSeconds(3), result.ForApplication("browser"));
    }

    [Fact]
    public void VideoKeepsReceivingCreditDuringIdleTime()
    {
        ActivityEstimate result = ActivityEstimator.Estimate(Signals("editor", idleSeconds: 130, playsVideo: true), TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.Zero, result.ForApplication("editor"));
        Assert.Equal(TimeSpan.FromSeconds(5), result.ForApplication("browser"));
        Assert.Equal(TimeSpan.FromSeconds(5), result.IdleDuration);
    }

    [Fact]
    public void FocusSwitchKeepsBothOpenTimesWithoutDoublingEstimatedUse()
    {
        var clock = new ManualClock(new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero));
        var tracker = new ActivitySessionTracker(clock);
        tracker.Observe(Signals("editor"));
        clock.Advance(TimeSpan.FromSeconds(2));
        tracker.Observe(Signals("browser"));
        clock.Advance(TimeSpan.FromSeconds(3));

        IReadOnlyList<ApplicationSession> sessions = tracker.Finish();
        ApplicationSession editor = Assert.Single(sessions, session => session.ProcessName == "editor");
        ApplicationSession browser = Assert.Single(sessions, session => session.ProcessName == "browser");
        Assert.All(sessions, session => Assert.Equal(TimeSpan.FromSeconds(5), session.Duration));
        Assert.Equal(TimeSpan.FromSeconds(2), editor.Metrics!.Value.Foreground);
        Assert.Equal(TimeSpan.FromSeconds(3), browser.Metrics!.Value.Foreground);
        Assert.Equal(TimeSpan.FromSeconds(5), tracker.EstimatedDuration);
    }

    [Fact]
    public void FinishAndResumeDoNotCountTheGap()
    {
        var clock = new ManualClock(new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero));
        var tracker = new ActivitySessionTracker(clock);
        tracker.Observe(Signals("editor"));
        clock.Advance(TimeSpan.FromSeconds(2));
        var before = tracker.Finish();
        clock.Advance(TimeSpan.FromHours(1));
        tracker.Observe(Signals("editor"));
        clock.Advance(TimeSpan.FromSeconds(3));

        var after = tracker.Finish();
        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(before, session => session.ProcessName == "editor").Duration);
        Assert.Equal(TimeSpan.FromSeconds(3), Assert.Single(after, session => session.ProcessName == "editor").Duration);
        Assert.Equal(TimeSpan.FromSeconds(5), tracker.EstimatedDuration);
    }

    [Fact]
    public void MidnightSplitsSessionsIntoDifferentDays()
    {
        var midnight = new DateTimeOffset(2026, 1, 11, 0, 0, 0, TimeSpan.Zero);
        var clock = new ManualClock(midnight.AddSeconds(-2));
        var tracker = new ActivitySessionTracker(clock);
        tracker.Observe(Signals("editor"));
        clock.Advance(TimeSpan.FromSeconds(5));

        ActivitySnapshot result = tracker.Observe(Signals("editor"));
        ApplicationSession before = Assert.Single(result.Completed, session => session.ProcessName == "editor");
        ApplicationSession after = Assert.Single(result.Open, session => session.ProcessName == "editor");
        Assert.NotEqual(before.Id, after.Id);
        Assert.Equal(midnight, before.EndedAtUtc);
        Assert.Equal(midnight, after.StartedAt);
        Assert.Equal(TimeSpan.FromSeconds(2), before.Duration);
        Assert.Equal(TimeSpan.FromSeconds(3), after.Duration);
    }

    private static ActivitySignals Signals(string foreground, int idleSeconds = 0, bool playsVideo = false)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "editor", "browser" };
        var areas = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["editor"] = 400_000, ["browser"] = 500_000 };
        var playing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (playsVideo)
        {
            playing.Add("browser");
        }
        return new(new(names, areas, foreground), new(true, playing, playing), TimeSpan.FromSeconds(idleSeconds));
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private long ticks;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => start.AddTicks(ticks);
        public void Advance(TimeSpan elapsed) => ticks += elapsed.Ticks;
    }
}
