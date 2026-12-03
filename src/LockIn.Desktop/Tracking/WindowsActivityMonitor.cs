using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace LockIn.Desktop.Tracking;

internal sealed class WindowsActivityMonitor : IDisposable
{
    private const int Destroy = 0x0002;
    private const int PowerBroadcast = 0x0218;
    private const int SessionChange = 0x02B1;
    private const int Suspend = 0x0004;
    private const int ResumeFromInput = 0x0007;
    private const int ResumeAutomatically = 0x0012;
    private const int SessionLock = 0x0007;
    private const int SessionUnlock = 0x0008;
    private const int SessionInfoEx = 25;
    private const uint NotifyForThisSession = 0;

    private readonly HwndSource source;
    private readonly nint window;
    private readonly int sessionId;
    private long lastRegistrationAttempt = Stopwatch.GetTimestamp();

    public WindowsActivityMonitor(HwndSource source)
    {
        this.source = source;
        window = source.Handle;
        using Process process = Process.GetCurrentProcess();
        sessionId = process.SessionId;

        source.AddHook(HandleMessage);
        HasSessionNotifications = WTSRegisterSessionNotification(window, NotifyForThisSession);
        if (ReadLockedState() == true)
        {
            PauseReasons = WindowsPauseReason.Locked;
        }
    }

    public bool HasSessionNotifications { get; private set; }
    public WindowsPauseReason PauseReasons { get; private set; }
    public event EventHandler? PauseChanged;

    public void RetrySessionRegistration()
    {
        if (HasSessionNotifications || Stopwatch.GetElapsedTime(lastRegistrationAttempt) < TimeSpan.FromSeconds(5))
        {
            return;
        }

        lastRegistrationAttempt = Stopwatch.GetTimestamp();
        HasSessionNotifications = WTSRegisterSessionNotification(window, NotifyForThisSession);
        if (HasSessionNotifications && ReadLockedState() is bool locked)
        {
            SetPauseReasons(locked ? PauseReasons | WindowsPauseReason.Locked : PauseReasons & ~WindowsPauseReason.Locked);
        }
    }

    private nint HandleMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Destroy)
        {
            Unregister();
            return 0;
        }

        WindowsPauseReason next = PauseReasons;
        if (message == SessionChange && lParam == sessionId)
        {
            next = (int)wParam switch
            {
                SessionLock => next | WindowsPauseReason.Locked,
                SessionUnlock => next & ~WindowsPauseReason.Locked,
                _ => next
            };
        }
        else if (message == PowerBroadcast)
        {
            switch ((int)wParam)
            {
                case Suspend:
                    next |= WindowsPauseReason.Suspended;
                    handled = true;
                    break;
                case ResumeAutomatically:
                case ResumeFromInput:
                    next &= ~WindowsPauseReason.Suspended;
                    if (ReadLockedState() == true)
                    {
                        next |= WindowsPauseReason.Locked;
                    }
                    handled = true;
                    break;
            }
        }

        SetPauseReasons(next);
        return handled ? 1 : 0;
    }

    private void SetPauseReasons(WindowsPauseReason next)
    {
        if (next != PauseReasons)
        {
            PauseReasons = next;
            PauseChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool? ReadLockedState()
    {
        if (!WTSQuerySessionInformationW(0, sessionId, SessionInfoEx, out nint buffer, out uint size))
        {
            return null;
        }

        try
        {
            if (size < Marshal.SizeOf<SessionInfoPrefix>())
            {
                return null;
            }

            SessionInfoPrefix info = Marshal.PtrToStructure<SessionInfoPrefix>(buffer);
            return info.Level == 1 ? info.Data.Flags switch
            {
                0 => true,
                1 => false,
                _ => null
            } : null;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    public void Dispose()
    {
        Unregister();
        if (!source.IsDisposed)
        {
            source.RemoveHook(HandleMessage);
        }
    }

    private void Unregister()
    {
        if (HasSessionNotifications)
        {
            WTSUnRegisterSessionNotification(window);
            HasSessionNotifications = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SessionInfoPrefix
    {
        public uint Level;
        public SessionDataPrefix Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct SessionDataPrefix
    {
        [FieldOffset(0)]
        public long Alignment;

        [FieldOffset(8)]
        public int Flags;
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(nint window, uint flags);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(nint window);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(
        nint server, int sessionId, int informationClass, out nint buffer, out uint size);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(nint buffer);
}

[Flags]
internal enum WindowsPauseReason
{
    None = 0,
    Locked = 1,
    Suspended = 2
}
