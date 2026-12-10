using System.Drawing;
using System.IO;
using System.Security;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace LockIn.Desktop;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu;

    public TrayIcon(Action openDashboard, Func<bool> toggleManualPause, WindowsStartup startup, Action exit)
    {
        WindowsFormsHost.EnableWindowsFormsInterop();
        menu = new ContextMenuStrip();
        menu.Items.Add("Open LOCK.IN", null, (_, _) => openDashboard());
        var trackingItem = new ToolStripMenuItem("Pause tracking");
        menu.Items.Add(trackingItem);
        var startupItem = new ToolStripMenuItem("Start with Windows");
        menu.Items.Add(startupItem);
        menu.Items.Add("Exit", null, (_, _) => exit());

        menu.Opening += (_, _) =>
        {
            try
            {
                startupItem.Checked = startup.IsEnabled();
                startupItem.Enabled = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
            {
                startupItem.Enabled = false;
            }
        };
        startupItem.Click += (_, _) =>
        {
            try
            {
                bool enabled = !startup.IsEnabled();
                startup.SetEnabled(enabled);
                startupItem.Checked = enabled;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
            {
                MessageBox.Show($"Could not change Windows startup.\n\n{error.Message}",
                    "LOCK.IN", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        icon = new NotifyIcon
        {
            Text = "LOCK.IN",
            Icon = SystemIcons.Application,
            ContextMenuStrip = menu
        };
        trackingItem.Click += (_, _) =>
        {
            bool manuallyPaused = toggleManualPause();
            trackingItem.Text = manuallyPaused ? "Resume tracking" : "Pause tracking";
            icon.Text = manuallyPaused ? "LOCK.IN · Tracking paused" : "LOCK.IN";
        };
        icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                openDashboard();
            }
        };
        icon.BalloonTipClicked += (_, _) => openDashboard();
        icon.Visible = true;
    }

    public void ShowDailyLimitAlerts(IReadOnlyList<string> messages)
    {
        string text = messages.Count == 1 ? messages[0]
            : $"{messages[0]} {messages.Count - 1} more limit update(s). Open App Limits for details.";
        icon.ShowBalloonTip(5000, "LOCK.IN · App Limits", text, ToolTipIcon.Info);
    }

    public void ShowFocusReminder(string message) =>
        icon.ShowBalloonTip(5000, "LOCK.IN · Focus Mode", message, ToolTipIcon.Info);

    public void Dispose()
    {
        icon.Dispose();
        menu.Dispose();
    }
}
