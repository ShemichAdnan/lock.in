namespace LockIn.Desktop.Tracking;

internal static class ActivityEstimator
{
    private static readonly TimeSpan RecentInputWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(2);
    private const long MinimumBrowserWindowArea = 240_000;
    private static readonly HashSet<string> BrowsersUsingGenericMediaType = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "opera", "vivaldi"
    };

    public static ActivityEstimate Estimate(ActivitySignals signals, TimeSpan elapsed)
    {
        string? foreground = signals.Applications.ForegroundProcessName;
        if (foreground is not null && !signals.Applications.ProcessNames.Contains(foreground))
        {
            foreground = null;
        }

        TimeSpan inputActive = BeforeThreshold(signals.TimeSinceInput, IdleThreshold, elapsed);
        TimeSpan idle = signals.TimeSinceInput.HasValue ? elapsed - inputActive : TimeSpan.Zero;
        long foregroundArea = foreground is null ? 0 : signals.Applications.WindowAreas.GetValueOrDefault(foreground);
        string[] playbackCandidates = signals.Media.Playing
            .Where(name => signals.Applications.WindowAreas.TryGetValue(name, out long area) &&
                (signals.Media.Video.Contains(name) ||
                 (BrowsersUsingGenericMediaType.Contains(name) && area >= Math.Max(foregroundArea, MinimumBrowserWindowArea))))
            .Take(2)
            .ToArray();
        if (playbackCandidates.Length == 1)
        {
            TimeSpan focusedTime = foreground is null
                ? TimeSpan.Zero
                : BeforeThreshold(signals.TimeSinceInput, RecentInputWindow, elapsed);
            return new(foreground, focusedTime, playbackCandidates[0], elapsed - focusedTime, idle);
        }

        bool foregroundPlaying = foreground is not null && signals.Media.Playing.Contains(foreground);
        return new(foreground, foregroundPlaying ? elapsed : inputActive, null, TimeSpan.Zero, idle);
    }

    private static TimeSpan BeforeThreshold(TimeSpan? timeSinceInput, TimeSpan threshold, TimeSpan elapsed)
    {
        if (timeSinceInput is null || timeSinceInput >= threshold)
        {
            return TimeSpan.Zero;
        }

        TimeSpan untilThreshold = threshold - timeSinceInput.Value;
        return untilThreshold < elapsed ? untilThreshold : elapsed;
    }
}

internal sealed record ActivitySignals(OpenApplications Applications, MediaActivity Media, TimeSpan? TimeSinceInput);

internal readonly record struct ActivityEstimate(
    string? ForegroundName, TimeSpan ForegroundDuration, string? PlaybackName, TimeSpan PlaybackDuration, TimeSpan IdleDuration)
{
    public TimeSpan ForApplication(string name)
    {
        TimeSpan duration = TimeSpan.Zero;
        if (StringComparer.OrdinalIgnoreCase.Equals(name, ForegroundName))
        {
            duration += ForegroundDuration;
        }
        if (StringComparer.OrdinalIgnoreCase.Equals(name, PlaybackName))
        {
            duration += PlaybackDuration;
        }
        return duration;
    }
}
