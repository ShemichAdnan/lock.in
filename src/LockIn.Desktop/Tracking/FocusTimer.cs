namespace LockIn.Desktop.Tracking;

internal sealed class FocusTimer(TimeProvider clock)
{
    private TimeSpan remaining;
    private long startedAt;

    public FocusTimerState State { get; private set; }
    public bool IsActive => State is FocusTimerState.Running or FocusTimerState.Paused;

    public void Start(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        remaining = duration;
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

            remaining = TimeSpan.Zero;
            State = FocusTimerState.Completed;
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
        ReadRemaining();
        if (IsActive)
        {
            remaining = TimeSpan.Zero;
            State = FocusTimerState.Stopped;
        }
    }

    private void Resume()
    {
        startedAt = clock.GetTimestamp();
        State = FocusTimerState.Running;
    }
}

internal enum FocusTimerState
{
    Ready,
    Running,
    Paused,
    Completed,
    Stopped
}
