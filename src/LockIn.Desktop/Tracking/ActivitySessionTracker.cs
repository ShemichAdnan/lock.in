namespace LockIn.Desktop.Tracking;

internal sealed class ActivitySessionTracker(TimeProvider clock)
{
    private readonly Dictionary<string, ApplicationSession> openSessions = new(StringComparer.OrdinalIgnoreCase);
    private ActivitySignals? previous;
    private long previousTimestamp;
    private DateTimeOffset previousUtc;
    private DateTimeOffset nextMidnight;

    public Guid RunId { get; } = Guid.NewGuid();
    public TimeSpan IdleDuration { get; private set; }
    public TimeSpan EstimatedDuration { get; private set; }
    public Dictionary<(DateOnly Day, int Hour), TimeSpan> PendingHourlyUsage { get; } = new();
    public Dictionary<DateOnly, int> PendingFocusSwitches { get; } = new();

    public ActivitySnapshot Observe(ActivitySignals signals)
    {
        long now = clock.GetTimestamp();
        DateTimeOffset utcNow = clock.GetUtcNow();
        var completed = new List<ApplicationSession>();
        TrackUntil(now, utcNow, completed);
        CountFocusSwitch(signals.Applications, utcNow);

        IReadOnlySet<string> openProcessNames = signals.Applications.ProcessNames;
        foreach (string name in openSessions.Keys.Where(name => !openProcessNames.Contains(name)).ToArray())
        {
            completed.Add(openSessions[name]);
            openSessions.Remove(name);
        }

        StartSessions(openProcessNames, utcNow);

        if (previous is null || utcNow < previousUtc || utcNow >= nextMidnight)
        {
            nextMidnight = LocalDay.StartUtc(LocalDay.DateAt(utcNow, clock.LocalTimeZone).AddDays(1), clock.LocalTimeZone);
        }
        previousTimestamp = now;
        previousUtc = utcNow;
        previous = signals;
        return new(openSessions.Values.ToArray(), completed);
    }

    private void CountFocusSwitch(OpenApplications current, DateTimeOffset utcNow)
    {
        string? foreground = TrackedForeground(current);
        if (foreground is null)
        {
            return;
        }

        DateOnly day = LocalDay.DateAt(utcNow, clock.LocalTimeZone);
        string? lastForeground = previous is { } last ? TrackedForeground(last.Applications) : null;
        if (lastForeground is not null && !StringComparer.OrdinalIgnoreCase.Equals(lastForeground, foreground))
        {
            PendingFocusSwitches[day] = PendingFocusSwitches.GetValueOrDefault(day) + 1;
        }
        else if (lastForeground is null || day != LocalDay.DateAt(previousUtc, clock.LocalTimeZone))
        {
            PendingFocusSwitches.TryAdd(day, 0);
        }
    }

    private static string? TrackedForeground(OpenApplications applications) =>
        applications.ForegroundProcessName is string name && applications.ProcessNames.Contains(name) ? name : null;

    public IReadOnlyList<ApplicationSession> Finish()
    {
        var completed = new List<ApplicationSession>();
        TrackUntil(clock.GetTimestamp(), clock.GetUtcNow(), completed);
        previous = null;
        completed.AddRange(openSessions.Values);
        openSessions.Clear();
        return completed;
    }

    public ActivitySnapshot? ExcludeApplication(string name, TimeSpan? timeSinceInput)
    {
        if (previous is not ActivitySignals signals || !signals.Applications.ProcessNames.Contains(name))
        {
            return null;
        }

        StringComparer comparer = StringComparer.OrdinalIgnoreCase;
        var names = new HashSet<string>(signals.Applications.ProcessNames, comparer);
        var areas = new Dictionary<string, long>(signals.Applications.WindowAreas, comparer);
        names.Remove(name);
        areas.Remove(name);
        string? foreground = signals.Applications.ForegroundProcessName;
        var applications = new OpenApplications(names, areas, comparer.Equals(foreground, name) ? null : foreground);
        return Observe(signals with { Applications = applications, TimeSinceInput = timeSinceInput });
    }

    private void TrackUntil(long now, DateTimeOffset utcNow, List<ApplicationSession> completed)
    {
        if (previous is not ActivitySignals signals)
        {
            return;
        }

        TimeSpan remaining = clock.GetElapsedTime(previousTimestamp, now);
        DateTimeOffset cursor = previousUtc;
        while (nextMidnight <= utcNow && remaining > TimeSpan.Zero)
        {
            DateTimeOffset boundary = nextMidnight;
            TimeSpan beforeMidnight = TimeSpan.FromTicks(Math.Clamp((boundary - cursor).Ticks, 0, remaining.Ticks));
            TrackInterval(signals, beforeMidnight, cursor, boundary);
            completed.AddRange(openSessions.Values);
            openSessions.Clear();

            remaining -= beforeMidnight;
            if (remaining > TimeSpan.Zero)
            {
                StartSessions(signals.Applications.ProcessNames, boundary);
                signals = signals with { TimeSinceInput = signals.TimeSinceInput + beforeMidnight };
            }

            cursor = boundary;
            nextMidnight = LocalDay.StartUtc(LocalDay.DateAt(boundary, clock.LocalTimeZone).AddDays(1), clock.LocalTimeZone);
        }

        TrackInterval(signals, remaining, cursor, utcNow);
    }

    private void StartSessions(IEnumerable<string> processNames, DateTimeOffset startedAt)
    {
        foreach (string name in processNames)
        {
            if (!openSessions.ContainsKey(name))
            {
                openSessions.Add(name, new(Guid.NewGuid(), name, startedAt, TimeSpan.Zero, new SessionMetrics()));
            }
        }
    }

    private void TrackInterval(ActivitySignals signals, TimeSpan duration, DateTimeOffset startedAtUtc, DateTimeOffset endedAtUtc)
    {
        ActivityEstimate estimate = ActivityEstimator.Estimate(signals, duration);
        IdleDuration += estimate.IdleDuration;
        TimeSpan intervalEstimated = TimeSpan.Zero;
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
                Metrics = new(metrics.Foreground + foreground, metrics.Media + media, metrics.Estimated + estimated),
                EndedAtUtc = endedAtUtc >= (session.EndedAtUtc ?? session.StartedAt)
                    ? endedAtUtc
                    : session.EndedAtUtc
            };
            intervalEstimated += estimated;
        }
        EstimatedDuration += intervalEstimated;
        if (intervalEstimated > TimeSpan.Zero)
        {
            DateTimeOffset localStart = TimeZoneInfo.ConvertTime(startedAtUtc, clock.LocalTimeZone);
            var bucket = (DateOnly.FromDateTime(localStart.DateTime), localStart.Hour);
            PendingHourlyUsage[bucket] = PendingHourlyUsage.GetValueOrDefault(bucket) + intervalEstimated;
        }
    }
}

internal readonly record struct SessionMetrics(TimeSpan Foreground, TimeSpan Media, TimeSpan Estimated);
internal sealed record ApplicationSession(Guid Id, string ProcessName, DateTimeOffset StartedAt,
    TimeSpan Duration, SessionMetrics? Metrics, DateTimeOffset? EndedAtUtc = null);

internal sealed record ActivitySnapshot(
    IReadOnlyList<ApplicationSession> Open,
    IReadOnlyList<ApplicationSession> Completed);
