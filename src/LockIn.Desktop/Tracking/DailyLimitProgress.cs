namespace LockIn.Desktop.Tracking;

internal readonly record struct DailyLimitProgress(TimeSpan Limit, TimeSpan Used)
{
    public TimeSpan Remaining => Used >= Limit ? TimeSpan.Zero : Limit - Used;
    public double Percent => Math.Min(100, 100 * Used.TotalSeconds / Limit.TotalSeconds);
}
