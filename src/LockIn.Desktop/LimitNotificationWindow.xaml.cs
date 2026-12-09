using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace LockIn.Desktop;

public partial class LimitNotificationWindow : Window
{
    private readonly ObservableCollection<LimitNotification> notifications = [];
    private readonly Func<LimitNotification, string?> applyExtension;

    internal LimitNotificationWindow(Func<LimitNotification, string?> applyExtension)
    {
        InitializeComponent();
        this.applyExtension = applyExtension;
        Alerts.ItemsSource = notifications;
        SizeChanged += (_, _) =>
        {
            Rect workArea = SystemParameters.WorkArea;
            Left = workArea.Right - ActualWidth - 12;
            Top = Math.Max(workArea.Top, workArea.Bottom - ActualHeight - 12);
        };
    }

    internal void ShowAlerts(IEnumerable<LimitNotification> alerts)
    {
        foreach (LimitNotification alert in alerts)
        {
            LimitNotification? previous = notifications.FirstOrDefault(item =>
                item.Scope == alert.Scope && StringComparer.OrdinalIgnoreCase.Equals(item.Name, alert.Name));
            if (previous is not null)
            {
                notifications.Remove(previous);
            }
            notifications.Add(alert);
        }
        Show();
    }

    private void Extend(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LimitNotification alert })
        {
            return;
        }

        if (applyExtension(alert) is string error)
        {
            MessageBox.Show(this, error, Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        notifications.Remove(alert);
        if (notifications.Count == 0)
        {
            Close();
        }
    }
}
