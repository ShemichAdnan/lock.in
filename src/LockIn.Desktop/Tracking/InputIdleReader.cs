using System.Runtime.InteropServices;

namespace LockIn.Desktop.Tracking;

internal static class InputIdleReader
{
    public static TimeSpan? ReadIdleDuration()
    {
        LastInputInfo input = new() { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref input))
        {
            return null;
        }

        int elapsedMilliseconds = unchecked((int)(GetTickCount() - input.TickCount));
        return elapsedMilliseconds >= 0 ? TimeSpan.FromMilliseconds(elapsedMilliseconds) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint TickCount;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo input);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetTickCount();
}
