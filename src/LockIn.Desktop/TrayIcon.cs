using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace LockIn.Desktop;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu;

    public TrayIcon(Action openDashboard, Action exit)
    {
        WindowsFormsHost.EnableWindowsFormsInterop();
        menu = new ContextMenuStrip();
        menu.Items.Add("Open LOCK.IN", null, (_, _) => openDashboard());
        menu.Items.Add("Exit", null, (_, _) => exit());

        icon = new NotifyIcon
        {
            Text = "LOCK.IN",
            Icon = SystemIcons.Application,
            ContextMenuStrip = menu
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
