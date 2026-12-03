namespace LockIn.Desktop.Tracking;

internal sealed class ActivitySessionTracker(TimeProvider clock)
{
    private readonly Dictionary<string, ApplicationSession> openSessions = new(StringComparer.OrdinalIgnoreCase);
    private ActivitySignals? previous;
    private long previousTimestamp;

    public Guid RunId { get; } = Guid.NewGuid();
    public TimeSpan IdleDuration { get; private set; }
    public TimeSpan EstimatedDuration { get; private set; }

    public ActivitySnapshot Observe(ActivitySignals signals)
    {
        long now = clock.GetTimestamp();
        DateTimeOffset startedAt = clock.GetUtcNow();
        if (previous is not null)
        {
            TrackInterval(previous, clock.GetElapsedTime(previousTimestamp, now));
        }

        IReadOnlySet<string> openProcessNames = signals.Applications.ProcessNames;
        var completed = new List<ApplicationSession>();

        foreach (string name in openSessions.Keys.Where(name => !openProcessNames.Contains(name)).ToArray())
        {
            completed.Add(openSessions[name]);
            openSessions.Remove(name);
        }

        foreach (string name in openProcessNames)
        {
            if (!openSessions.ContainsKey(name))
            {
                openSessions.Add(name, new(Guid.NewGuid(), name, startedAt, TimeSpan.Zero, new SessionMetrics()));
            }
        }

        previousTimestamp = now;
        previous = signals;
        return new(openSessions.Values.ToArray(), completed);
    }

    public IReadOnlyList<ApplicationSession> Finish()
    {
        if (previous is not null)
        {
            TrackInterval(previous, clock.GetElapsedTime(previousTimestamp));
            previous = null;
        }

        ApplicationSession[] completed = openSessions.Values.ToArray();
        openSessions.Clear();
        return completed;
    }

    private void TrackInterval(ActivitySignals signals, TimeSpan duration)
    {
        ActivityEstimate estimate = ActivityEstimator.Estimate(signals, duration);
        IdleDuration += estimate.IdleDuration;
        foreach (string name in openSessions.Keys.ToArray())
        {
            ApplicationSession session = openSessions[name];
            SessionMetrics metrics = session.Metrics.GetValueOrDefault();
            TimeSpan estimated = estimate.ForApplication(name);
            TimeSpan foreground = StringComparer.OrdinalIgnoreCase.Equals(name, signals.Applications.ForegroundProcessName)
                ? duration
                : TimeSpan.Zero;
            TimeSpan media = signals.Media.Playing.Contains(name) ? duration : TimeSpan.Zero;
            openSessions[name] = session with
            {
                Duration = session.Duration + duration,
                Metrics = new(metrics.Foreground + foreground, metrics.Media + media, metrics.Estimated + estimated)
            };
            EstimatedDuration += estimated;
        }
    }
}

internal readonly record struct SessionMetrics(TimeSpan Foreground, TimeSpan Media, TimeSpan Estimated);
internal sealed record ApplicationSession(Guid Id, string ProcessName, DateTimeOffset StartedAt,
    TimeSpan Duration, SessionMetrics? Metrics);

internal sealed record ActivitySnapshot(
    IReadOnlyList<ApplicationSession> Open,
    IReadOnlyList<ApplicationSession> Completed);
