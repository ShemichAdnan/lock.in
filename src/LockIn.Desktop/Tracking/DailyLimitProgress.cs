namespace LockIn.Desktop.Tracking;

internal readonly record struct DailyLimitProgress(TimeSpan Limit, TimeSpan Used)
{
    public TimeSpan Remaining => Used >= Limit ? TimeSpan.Zero : Limit - Used;
    public double Percent => Math.Min(100, 100 * Used.TotalSeconds / Limit.TotalSeconds);
    public DailyLimitAlertLevel AlertLevel => Remaining == TimeSpan.Zero ? DailyLimitAlertLevel.Reached
        : Remaining.Ticks <= Math.Min(TimeSpan.FromMinutes(5).Ticks, Limit.Ticks / 5)
            ? DailyLimitAlertLevel.Warning : DailyLimitAlertLevel.None;
}

internal enum DailyLimitAlertLevel { None, Warning, Reached }
