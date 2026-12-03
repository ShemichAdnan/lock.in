using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LockIn.Desktop.Tracking;

internal static class ForegroundApplicationReader
{
    public static string? ReadProcessName()
    {
        nint window = GetForegroundWindow();
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0)
        {
            return null;
        }

        try
        {
            using Process process = Process.GetProcessById(unchecked((int)processId));
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
