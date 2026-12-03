using System.Windows;
using System.Windows.Threading;
using LockIn.Desktop.Tracking;

namespace LockIn.Desktop;

public partial class MainWindow : Window
{
    private readonly ActivitySessionTracker sessionTracker = new(TimeProvider.System, TimeSpan.FromMinutes(1));
    private readonly DispatcherTimer foregroundTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1)
    };

    public MainWindow()
    {
        InitializeComponent();

        foregroundTimer.Tick += RefreshForegroundApplication;
        RefreshForegroundApplication(this, EventArgs.Empty);
        foregroundTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        foregroundTimer.Stop();
        foregroundTimer.Tick -= RefreshForegroundApplication;
        base.OnClosed(e);
    }

    private void RefreshForegroundApplication(object? sender, EventArgs e)
    {
        string? processName = ForegroundApplicationReader.ReadProcessName();
        TimeSpan? idleDuration = InputIdleReader.ReadIdleDuration();
        CompletedApplicationSession? completedSession = sessionTracker.Observe(processName, idleDuration);

        ForegroundProcessName.Text = processName ?? "No foreground application detected";
        CurrentSessionDuration.Text = (sessionTracker.IsIdle, processName) switch
        {
            (true, _) => "Paused due to inactivity",
            (_, null) => "—",
            _ => FormatDuration(sessionTracker.CurrentDuration)
        };

        if (completedSession is not null)
        {
            CompletedSessions.Items.Insert(
                0, $"{completedSession.ProcessName} · {FormatDuration(completedSession.Duration)}");
        }
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return $"{(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
    }
}
