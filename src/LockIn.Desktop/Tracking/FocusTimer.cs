namespace LockIn.Desktop.Tracking;

internal sealed class FocusTimer(TimeProvider clock)
{
    private TimeSpan remaining;
    private long startedAt;
    private Guid sessionId;
    private DateTimeOffset sessionStartedAt;
    private TimeSpan plannedDuration;
    private FocusSessionResult? result;

    public FocusTimerState State { get; private set; }
    public bool IsActive => State is FocusTimerState.Running or FocusTimerState.Paused;

    public void Start(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        sessionId = Guid.NewGuid();
        sessionStartedAt = clock.GetUtcNow();
        plannedDuration = remaining = duration;
        Resume();
    }

    public TimeSpan ReadRemaining()
    {
        if (State == FocusTimerState.Running)
        {
            TimeSpan timeLeft = remaining - clock.GetElapsedTime(startedAt);
            if (timeLeft > TimeSpan.Zero)
            {
                return timeLeft;
            }

            Finish(FocusTimerState.Completed, plannedDuration);
        }
        return remaining;
    }

    public void TogglePause()
    {
        if (State == FocusTimerState.Paused)
        {
            Resume();
        }
        else if (State == FocusTimerState.Running)
        {
            remaining = ReadRemaining();
            if (State == FocusTimerState.Running)
            {
                State = FocusTimerState.Paused;
            }
        }
    }

    public void Stop()
    {
        TimeSpan timeLeft = ReadRemaining();
        if (IsActive)
        {
            Finish(FocusTimerState.Stopped, plannedDuration - timeLeft);
        }
    }

    public FocusSessionResult? TakeResult()
    {
        FocusSessionResult? finished = result;
        result = null;
        return finished;
    }

    private void Finish(FocusTimerState outcome, TimeSpan elapsed)
    {
        result = new(sessionId, sessionStartedAt, plannedDuration, elapsed, outcome == FocusTimerState.Completed);
        remaining = TimeSpan.Zero;
        State = outcome;
    }

    private void Resume()
    {
        startedAt = clock.GetTimestamp();
        State = FocusTimerState.Running;
    }
}

internal sealed record FocusSessionResult(Guid Id, DateTimeOffset StartedAt, TimeSpan Planned, TimeSpan Elapsed, bool Completed);

internal enum FocusTimerState
{
    Ready,
    Running,
    Paused,
    Completed,
    Stopped
}
