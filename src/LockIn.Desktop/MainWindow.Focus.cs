using System.Windows;
using LockIn.Desktop.Tracking;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private readonly FocusTimer focusTimer = new(new WindowsAwakeClock());

    private void StartFocusSession(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(FocusMinutes.Text, out int minutes) || minutes is < 1 or > 1440)
        {
            FocusStatus.Text = "Enter a whole number from 1 to 1440.";
            return;
        }

        focusTimer.Start(TimeSpan.FromMinutes(minutes));
        RefreshFocusTimer();
    }

    private void ToggleFocusPause(object sender, RoutedEventArgs e)
    {
        focusTimer.TogglePause();
        RefreshFocusTimer();
    }

    private void StopFocusSession(object sender, RoutedEventArgs e)
    {
        focusTimer.Stop();
        RefreshFocusTimer();
    }

    private void RefreshFocusTimer()
    {
        TimeSpan remaining = focusTimer.ReadRemaining();
        if (!CanRefreshDashboard || !FocusTab.IsSelected)
        {
            return;
        }

        FocusCountdown.Text = FormatDuration(TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds)));
        FocusMinutes.IsEnabled = !focusTimer.IsActive;
        StartFocusButton.IsEnabled = !focusTimer.IsActive;
        PauseFocusButton.IsEnabled = focusTimer.IsActive;
        PauseFocusButton.Content = focusTimer.State == FocusTimerState.Paused ? "Resume" : "Pause";
        StopFocusButton.IsEnabled = focusTimer.IsActive;
        FocusStatus.Text = focusTimer.State switch
        {
            FocusTimerState.Running => "Focus session in progress.",
            FocusTimerState.Paused => "Focus session paused.",
            FocusTimerState.Completed => "Focus session completed.",
            FocusTimerState.Stopped => "Focus session ended early.",
            _ => ""
        };
    }
}
