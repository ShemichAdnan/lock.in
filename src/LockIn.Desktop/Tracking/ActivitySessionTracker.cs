namespace LockIn.Desktop.Tracking;

internal sealed class ActivitySessionTracker(TimeProvider clock)
{
    private string? currentProcessName;
    private long startedAt;

    public TimeSpan CurrentDuration { get; private set; }

    public CompletedApplicationSession? Observe(string? processName)
    {
        long now = clock.GetTimestamp();
        if (string.Equals(currentProcessName, processName, StringComparison.OrdinalIgnoreCase))
        {
            CurrentDuration = currentProcessName is null
                ? TimeSpan.Zero
                : clock.GetElapsedTime(startedAt, now);
            return null;
        }

        CompletedApplicationSession? completedSession = currentProcessName is null
            ? null
            : new(currentProcessName, clock.GetElapsedTime(startedAt, now));

        currentProcessName = processName;
        startedAt = now;
        CurrentDuration = TimeSpan.Zero;
        return completedSession;
    }
}

internal sealed record CompletedApplicationSession(string ProcessName, TimeSpan Duration);
