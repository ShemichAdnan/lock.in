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
    private readonly MediaActivityReader mediaReader = new();
    private readonly TimeSpan previousEstimated;
    private readonly TimeSpan previousIdle;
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
        (previousEstimated, previousIdle) = sessionStore.ReadTotals();
        UpdateTotals();

        foreach (ApplicationSession session in sessionStore.ReadRecent(VisibleHistoryLimit))
        {
            RecentSessions.Items.Add(FormatHistory(session));
        }

        Loaded += ConnectMedia;
        activityTimer.Tick += RefreshApplications;
        activityTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        activityTimer.Stop();
        activityTimer.Tick -= RefreshApplications;
        pendingSessions.AddRange(sessionTracker.Finish().Completed);
        if (!SaveSessions(pendingSessions))
        {
            MessageBox.Show("The last recorded sessions could not be saved.",
                "LOCK.IN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        base.OnClosed(e);
    }

    private async void ConnectMedia(object sender, RoutedEventArgs e)
    {
        Loaded -= ConnectMedia;
        await mediaReader.ConnectAsync();
    }

    private void RefreshApplications(object? sender, EventArgs e)
    {
        OpenApplications? applications = ApplicationWindowReader.Read();
        if (applications is null)
        {
            return;
        }

        MediaActivity media = mediaReader.Read(applications.ProcessNames);
        ActivitySnapshot snapshot = sessionTracker.Observe(new(applications, media, InputIdleReader.ReadIdleDuration()));
        ForegroundProcessName.Text = applications.ForegroundProcessName ?? "No foreground application detected";
        MediaStatus.Text = media.IsAvailable ? "" : "Windows media session information is unavailable.";
        UpdateTotals();

        OpenSessions.ItemsSource = snapshot.Open
            .OrderBy(session => session.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(ToRow)
            .ToArray();

        foreach (ApplicationSession session in snapshot.Completed)
        {
            pendingSessions.Add(session);
            RecentSessions.Items.Insert(0, FormatHistory(session));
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
            sessionStore.Save(sessions, sessionTracker.RunId, sessionTracker.IdleDuration);
            SavingStatus.Text = "";
            return true;
        }
        catch (SqliteException)
        {
            SavingStatus.Text = "Unable to save activity. LOCK.IN will retry.";
            return false;
        }
    }

    private void UpdateTotals()
    {
        EstimatedTotal.Text = $"Total estimated use   {FormatDuration(previousEstimated + sessionTracker.EstimatedDuration)}";
        IdleTotal.Text = $"Idle time (after 2 minutes)   {FormatDuration(previousIdle + sessionTracker.IdleDuration)}";
    }

    private static SessionRow ToRow(ApplicationSession session)
    {
        string open = FormatDuration(session.Duration);
        if (session.Metrics is not SessionMetrics metrics)
        {
            return new(session.ProcessName, open, "—", "—", "—", "—");
        }

        return new(session.ProcessName, open, FormatDuration(metrics.Foreground),
            FormatDuration(session.Duration - metrics.Foreground),
            FormatDuration(metrics.Media), FormatDuration(metrics.Estimated));
    }

    private static string FormatHistory(ApplicationSession session)
    {
        SessionRow row = ToRow(session);
        return session.Metrics is null
            ? $"{row.Application} · Open {row.Open} · Earlier version"
            : $"{row.Application} · Open {row.Open} · Focus {row.Focus} · Background {row.Background} · Media {row.Media} · Estimated {row.Estimated}";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return $"{(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
    }

    private sealed record SessionRow(string Application, string Open, string Focus, string Background, string Media, string Estimated);
}
