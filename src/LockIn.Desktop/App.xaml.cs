using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using LockIn.Desktop.Storage;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class App : Application
{
    private SessionStore? sessionStore;
    private TrayIcon? trayIcon;
    private LimitNotificationWindow? limitNotificationWindow;
    private bool exitRequested;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string databasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LockIn", "activity.db");
        try
        {
            bool startInTray = e.Args.Contains(WindowsStartup.StartInTrayArgument, StringComparer.OrdinalIgnoreCase);
            StartDashboard(databasePath, startInTray);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException)
        {
            MessageBox.Show($"Could not open local activity storage.\n\n{error.Message}",
                "LOCK.IN", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void StartDashboard(string databasePath, bool startInTray)
    {
        sessionStore = new(databasePath);
        var dashboard = new MainWindow(sessionStore);
        MainWindow = dashboard;

        trayIcon = new(ShowDashboard, dashboard.ToggleManualPause, WindowsStartup.ForCurrentUser(), ExitFromTray);
        dashboard.DailyLimitAlerts += notifications => ShowLimitNotifications(dashboard, notifications);
        dashboard.FocusReminder += trayIcon.ShowFocusReminder;
        dashboard.Closing += HideDashboardOnClose;
        if (startInTray)
        {
            new WindowInteropHelper(dashboard).EnsureHandle();
        }
        else
        {
            dashboard.Show();
        }
    }

    private void ShowLimitNotifications(MainWindow dashboard, IReadOnlyList<LimitNotification> notifications)
    {
        string[] trayMessages = notifications.Where(notification => !notification.CanExtend)
            .OrderByDescending(notification => notification.Reached)
            .Select(notification => notification.Message).ToArray();
        if (trayMessages.Length > 0)
        {
            trayIcon?.ShowDailyLimitAlerts(trayMessages);
        }

        LimitNotification[] actionable = notifications.Where(notification => notification.CanExtend).ToArray();
        if (actionable.Length == 0)
        {
            return;
        }

        if (limitNotificationWindow is null)
        {
            limitNotificationWindow = new(dashboard.ApplyQuickExtension);
            limitNotificationWindow.Closed += (_, _) => limitNotificationWindow = null;
        }
        limitNotificationWindow.ShowAlerts(actionable);
    }

    private void HideDashboardOnClose(object? sender, CancelEventArgs e)
    {
        if (!exitRequested && sender is Window dashboard)
        {
            e.Cancel = true;
            dashboard.Hide();
        }
    }

    private void ShowDashboard()
    {
        if (exitRequested || MainWindow is not Window dashboard)
        {
            return;
        }

        if (!dashboard.IsVisible)
        {
            dashboard.Show();
        }
        if (dashboard.WindowState == WindowState.Minimized)
        {
            dashboard.WindowState = WindowState.Normal;
        }
        dashboard.Activate();
    }

    private void ExitFromTray()
    {
        exitRequested = true;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel)
        {
            exitRequested = true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        trayIcon?.Dispose();
        sessionStore?.Dispose();
        base.OnExit(e);
    }
}
