namespace LockIn.Desktop.Tracking;

internal sealed class ActivitySessionTracker(TimeProvider clock, TimeSpan idleThreshold)
{
    private string? currentProcessName;
    private long startedAt;

    public TimeSpan CurrentDuration { get; private set; }
    public bool IsIdle { get; private set; }

    public CompletedApplicationSession? Observe(string? foregroundProcessName, TimeSpan? idleDuration)
    {
        long now = clock.GetTimestamp();
        TimeSpan timeBeyondIdleThreshold = TimeSpan.Zero;
        if (idleDuration is TimeSpan idleFor)
        {
            IsIdle = idleFor >= idleThreshold;
            if (IsIdle)
            {
                timeBeyondIdleThreshold = idleFor - idleThreshold;
            }
        }

        string? activeProcessName = IsIdle ? null : foregroundProcessName;
        if (string.Equals(currentProcessName, activeProcessName, StringComparison.OrdinalIgnoreCase))
        {
            CurrentDuration = currentProcessName is null
                ? TimeSpan.Zero
                : clock.GetElapsedTime(startedAt, now);
            return null;
        }

        CompletedApplicationSession? completedSession = null;
        if (currentProcessName is not null)
        {
            TimeSpan duration = clock.GetElapsedTime(startedAt, now) - timeBeyondIdleThreshold;
            completedSession = new(currentProcessName, duration < TimeSpan.Zero ? TimeSpan.Zero : duration);
        }

        currentProcessName = activeProcessName;
        startedAt = now;
        CurrentDuration = TimeSpan.Zero;
        return completedSession;
    }
}

internal sealed record CompletedApplicationSession(string ProcessName, TimeSpan Duration);
