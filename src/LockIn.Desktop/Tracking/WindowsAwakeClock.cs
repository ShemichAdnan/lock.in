using System.Runtime.InteropServices;

namespace LockIn.Desktop.Tracking;

internal sealed class WindowsAwakeClock : TimeProvider
{
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        if (!QueryUnbiasedInterruptTime(out ulong ticks))
        {
            throw new InvalidOperationException("Windows awake time is unavailable.");
        }

        return (long)ticks;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryUnbiasedInterruptTime(out ulong ticks);
}
