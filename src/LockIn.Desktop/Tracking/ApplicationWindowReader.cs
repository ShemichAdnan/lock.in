using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LockIn.Desktop.Tracking;

internal static class ApplicationWindowReader
{
    private const uint OwnerWindow = 4;
    private const int ExtendedStyle = -20;
    private const int ToolWindow = 0x00000080;
    private const int AppWindow = 0x00040000;
    private const int CloakedAttribute = 14;
    private const uint AppOrInheritedCloak = 0x1 | 0x4;

    public static OpenApplications? Read(Func<string, bool> isExcluded)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var windowAreas = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var processNames = new Dictionary<uint, string?>();
        nint shell = GetShellWindow();
        nint foreground = GetForegroundWindow();

        bool completed = EnumWindows((window, _) =>
        {
            if (window != shell && IsApplicationWindow(window, out uint cloak) &&
                ReadProcessName(window, processNames) is string name && !isExcluded(name))
            {
                names.Add(name);
                if (cloak == 0 && !IsIconic(window) && GetWindowRect(window, out WindowRect rect))
                {
                    long area = Math.Max(0L, (long)rect.Right - rect.Left) *
                                Math.Max(0L, (long)rect.Bottom - rect.Top);
                    windowAreas[name] = Math.Max(windowAreas.GetValueOrDefault(name), area);
                }
            }

            return true;
        }, 0);

        if (!completed)
        {
            return null;
        }

        string? foregroundName = ReadProcessName(foreground, processNames);
        return new(names, windowAreas, foregroundName is not null && isExcluded(foregroundName) ? null : foregroundName);
    }

    private static bool IsApplicationWindow(nint window, out uint cloak)
    {
        cloak = 0;
        if (!IsWindowVisible(window))
        {
            return false;
        }

        int style = GetWindowLongW(window, ExtendedStyle);
        bool appearsOnTaskbar = (style & AppWindow) != 0 ||
            ((style & ToolWindow) == 0 && GetWindow(window, OwnerWindow) == 0 &&
             GetWindowTextLengthW(window) > 0);
        if (!appearsOnTaskbar)
        {
            return false;
        }

        if (DwmGetWindowAttribute(window, CloakedAttribute, out cloak, sizeof(uint)) != 0)
        {
            cloak = 0;
        }
        return (cloak & AppOrInheritedCloak) == 0;
    }

    private static string? ReadProcessName(nint window, Dictionary<uint, string?> processNames)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0 || processId == 0)
        {
            return null;
        }

        string? name = ResolveProcessName(processId, processNames);
        if (name == "ApplicationFrameHost")
        {
            string? hostedName = null;
            EnumChildWindows(window, (child, _) =>
            {
                if (GetWindowThreadProcessId(child, out uint childProcessId) != 0 &&
                    childProcessId != 0 && childProcessId != processId)
                {
                    hostedName = ResolveProcessName(childProcessId, processNames);
                }
                return hostedName is null;
            }, 0);
            return hostedName ?? name;
        }

        return name;
    }

    private static string? ResolveProcessName(uint processId, Dictionary<uint, string?> processNames)
    {
        if (processNames.TryGetValue(processId, out string? name))
        {
            return name;
        }

        try
        {
            using Process process = Process.GetProcessById(unchecked((int)processId));
            name = process.ProcessName;
        }
        catch (ArgumentException)
        {
            name = null;
        }
        catch (InvalidOperationException)
        {
            name = null;
        }
        catch (Win32Exception)
        {
            name = null;
        }

        processNames.Add(processId, name);
        return name;
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowCallback(nint window, nint state);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowCallback callback, nint state);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint parent, WindowCallback callback, nint state);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out WindowRect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowTextLengthW(nint window);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out uint value, uint size);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}

internal sealed record OpenApplications(
    IReadOnlySet<string> ProcessNames,
    IReadOnlyDictionary<string, long> WindowAreas,
    string? ForegroundProcessName);
