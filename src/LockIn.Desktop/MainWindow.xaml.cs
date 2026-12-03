using System.Windows;
using System.Windows.Threading;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow : Window
{
    private const int VisibleHistoryLimit = 50;
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(5);
    private readonly SessionStore sessionStore;
    private readonly ActivitySessionTracker sessionTracker = new(TimeProvider.System);
    private readonly List<ApplicationSession> pendingSessions = [];
    private readonly DispatcherTimer activityTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1)
    };
    private long lastSaveAttempt = TimeProvider.System.GetTimestamp();

    internal MainWindow(SessionStore sessionStore)
    {
        InitializeComponent();
        this.sessionStore = sessionStore;

        foreach (ApplicationSession session in sessionStore.ReadRecent(VisibleHistoryLimit))
        {
            RecentSessions.Items.Add(FormatSession(session));
        }

        activityTimer.Tick += RefreshApplications;
        activityTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        activityTimer.Stop();
        activityTimer.Tick -= RefreshApplications;
        pendingSessions.AddRange(sessionTracker.Observe(new HashSet<string>()).Completed);
        if (!SaveSessions(pendingSessions))
        {
            MessageBox.Show("The last recorded sessions could not be saved.",
                "LOCK.IN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        base.OnClosed(e);
    }

    private void RefreshApplications(object? sender, EventArgs e)
    {
        OpenApplications? applications = ApplicationWindowReader.Read();
        if (applications is null)
        {
            return;
        }

        ActivitySnapshot snapshot = sessionTracker.Observe(applications.ProcessNames);
        ForegroundProcessName.Text = applications.ForegroundProcessName ?? "No foreground application detected";

        OpenSessions.ItemsSource = snapshot.Open
            .OrderBy(session => session.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(FormatSession)
            .ToArray();

        foreach (ApplicationSession session in snapshot.Completed)
        {
            pendingSessions.Add(session);
            RecentSessions.Items.Insert(0, FormatSession(session));
            if (RecentSessions.Items.Count > VisibleHistoryLimit)
            {
                RecentSessions.Items.RemoveAt(VisibleHistoryLimit);
            }
        }

        if (TimeProvider.System.GetElapsedTime(lastSaveAttempt) >= SaveInterval)
        {
            lastSaveAttempt = TimeProvider.System.GetTimestamp();
            if (SaveSessions(pendingSessions.Concat(snapshot.Open)))
            {
                pendingSessions.Clear();
            }
        }
    }

    private bool SaveSessions(IEnumerable<ApplicationSession> sessions)
    {
        try
        {
            sessionStore.Save(sessions);
            SavingStatus.Text = "";
            return true;
        }
        catch (SqliteException)
        {
            SavingStatus.Text = "Unable to save activity. LOCK.IN will retry.";
            return false;
        }
    }

    private static string FormatSession(ApplicationSession session)
    {
        TimeSpan duration = session.Duration;
        return $"{session.ProcessName} · {(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
    }
}
