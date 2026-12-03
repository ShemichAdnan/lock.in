using System.Windows;
using System.Windows.Threading;
using LockIn.Desktop.Tracking;

namespace LockIn.Desktop;

public partial class MainWindow : Window
{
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
        ForegroundProcessName.Text = ForegroundApplicationReader.ReadProcessName()
            ?? "No foreground application detected";
    }
}
