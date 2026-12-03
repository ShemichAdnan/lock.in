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

    public static OpenApplications? Read()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var processNames = new Dictionary<uint, string?>();
        nint shell = GetShellWindow();
        nint foreground = GetForegroundWindow();

        bool completed = EnumWindows((window, _) =>
        {
            if (window != shell && IsApplicationWindow(window) &&
                ReadProcessName(window, processNames) is string name)
            {
                names.Add(name);
            }

            return true;
        }, 0);

        return completed ? new(names, ReadProcessName(foreground, processNames)) : null;
    }

    private static bool IsApplicationWindow(nint window)
    {
        if (!IsWindowVisible(window))
        {
            return false;
        }

        int style = GetWindowLongW(window, ExtendedStyle);
        bool appearsOnTaskbar = (style & AppWindow) != 0 ||
            ((style & ToolWindow) == 0 && GetWindow(window, OwnerWindow) == 0 &&
             GetWindowTextLengthW(window) > 0);
        return appearsOnTaskbar &&
            (DwmGetWindowAttribute(window, CloakedAttribute, out uint cloak, sizeof(uint)) != 0 ||
             (cloak & AppOrInheritedCloak) == 0);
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

internal sealed record OpenApplications(IReadOnlySet<string> ProcessNames, string? ForegroundProcessName);
