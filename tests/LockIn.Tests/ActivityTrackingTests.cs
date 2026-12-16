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
        Assert.Equal(TimeSpan.FromSeconds(2), tracker.PendingHourlyUsage[(new DateOnly(2026, 1, 10), 23)]);
        Assert.Equal(TimeSpan.FromSeconds(3), tracker.PendingHourlyUsage[(new DateOnly(2026, 1, 11), 0)]);
    }

    [Fact]
    public void FocusTimerCountsElapsedTimeAndCompletesAtZero()
    {
        var clock = new ManualClock(new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero));
        var timer = new FocusTimer(clock);
        timer.Start(TimeSpan.FromMinutes(1));
        clock.Advance(TimeSpan.FromSeconds(45));

        Assert.Equal(TimeSpan.FromSeconds(15), timer.ReadRemaining());
        Assert.Equal(FocusTimerState.Running, timer.State);

        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(TimeSpan.Zero, timer.ReadRemaining());
        Assert.Equal(FocusTimerState.Completed, timer.State);
        Assert.False(timer.IsActive);
        FocusSessionResult completed = Assert.IsType<FocusSessionResult>(timer.TakeResult());
        Assert.True(completed.Completed);
        Assert.Equal(TimeSpan.FromMinutes(1), completed.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(1), completed.Planned);
        Assert.Null(timer.TakeResult());
    }

    [Fact]
    public void FocusTimerPreservesTimeLeftWhilePausedAndCanEndEarly()
    {
        var clock = new ManualClock(new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero));
        var timer = new FocusTimer(clock);
        timer.Start(TimeSpan.FromMinutes(1));
        clock.Advance(TimeSpan.FromSeconds(20));
        timer.TogglePause();
        clock.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(FocusTimerState.Paused, timer.State);
        Assert.Equal(TimeSpan.FromSeconds(40), timer.ReadRemaining());

        timer.TogglePause();
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(30), timer.ReadRemaining());

        timer.Stop();
        Assert.Equal(FocusTimerState.Stopped, timer.State);
        Assert.Equal(TimeSpan.Zero, timer.ReadRemaining());
        FocusSessionResult stopped = Assert.IsType<FocusSessionResult>(timer.TakeResult());
        Assert.False(stopped.Completed);
        Assert.Equal(TimeSpan.FromSeconds(30), stopped.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(1), stopped.Planned);
        Assert.Equal(new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero), stopped.StartedAt);

        timer.Start(TimeSpan.FromMinutes(2));
        Assert.Equal(FocusTimerState.Running, timer.State);
        Assert.Equal(TimeSpan.FromMinutes(2), timer.ReadRemaining());
    }

    [Fact]
    public void AppSwitchesCountOnlyChangesBetweenTrackedAppsAndUseTheDestinationDay()
    {
        var day = new DateOnly(2026, 1, 10);
        var clock = new ManualClock(new(2026, 1, 10, 23, 59, 58, TimeSpan.Zero));
        var tracker = new ActivitySessionTracker(clock);
        tracker.Observe(Signals("editor"));
        tracker.Observe(Signals("EDITOR"));
        Assert.Equal(0, tracker.PendingFocusSwitches[day]);

        clock.Advance(TimeSpan.FromSeconds(3));
        tracker.Observe(Signals("browser"));
        tracker.Observe(Signals("untracked"));
        tracker.Observe(Signals("editor"));
        tracker.Finish();
        tracker.Observe(Signals("browser"));
        Assert.Equal(1, tracker.PendingFocusSwitches[day.AddDays(1)]);
    }

    [Fact]
    public void TimelineJoinsContinuousUseAndStartsNewEntriesOnSwitchIdleAndMidnight()
    {
        var start = new DateTimeOffset(2026, 1, 10, 23, 59, 50, TimeSpan.Zero);
        var clock = new ManualClock(start);
        var tracker = new ActivitySessionTracker(clock);
        tracker.Observe(Signals("editor"));
        clock.Advance(TimeSpan.FromSeconds(2));
        tracker.Observe(Signals("editor"));
        clock.Advance(TimeSpan.FromSeconds(3));
        tracker.Observe(Signals("browser"));
        clock.Advance(TimeSpan.FromSeconds(1));
        tracker.Observe(Signals("browser", idleSeconds: 130));
        clock.Advance(TimeSpan.FromSeconds(2));
        tracker.Observe(Signals("browser"));
        clock.Advance(TimeSpan.FromSeconds(4));
        tracker.Observe(Signals("browser"));

        ActivitySegment[] segments = tracker.PendingSegments.Values.OrderBy(segment => segment.StartedAt).ToArray();
        Assert.Equal(["editor", "browser", "browser", "browser"], segments.Select(segment => segment.ProcessName));
        Assert.Equal((start, start.AddSeconds(5)), (segments[0].StartedAt, segments[0].EndedAt));
        Assert.Equal((start.AddSeconds(5), start.AddSeconds(6)), (segments[1].StartedAt, segments[1].EndedAt));
        Assert.Equal((start.AddSeconds(8), start.AddSeconds(10)), (segments[2].StartedAt, segments[2].EndedAt));
        Assert.Equal((start.AddSeconds(10), start.AddSeconds(12)), (segments[3].StartedAt, segments[3].EndedAt));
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
