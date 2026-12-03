using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace LockIn.Desktop;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu;

    public TrayIcon(Action openDashboard, Func<bool> toggleManualPause, Action exit)
    {
        WindowsFormsHost.EnableWindowsFormsInterop();
        menu = new ContextMenuStrip();
        menu.Items.Add("Open LOCK.IN", null, (_, _) => openDashboard());
        var trackingItem = new ToolStripMenuItem("Pause tracking");
        menu.Items.Add(trackingItem);
        menu.Items.Add("Exit", null, (_, _) => exit());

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
        icon.Visible = true;
    }

    public void Dispose()
    {
        icon.Dispose();
        menu.Dispose();
    }
}
