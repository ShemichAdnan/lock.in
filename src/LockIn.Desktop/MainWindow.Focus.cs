using System.IO;
using System.Windows;
using System.Windows.Controls;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private readonly FocusTimer focusTimer = new(new WindowsAwakeClock());
    private readonly string? lockInProcessName = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
    private FocusReminderRules? focusReminders;
    private readonly Queue<FocusSessionResult> pendingFocusSessions = new();
    private long lastFocusSaveAttempt;

    internal event Action<string>? FocusReminder;

    private void FocusReminderModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FocusChoices is null)
        {
            return;
        }

        bool allowed = FocusReminderMode.SelectedItem == FocusAllowedMode;
        FocusChoices.Visibility = allowed || FocusReminderMode.SelectedItem == FocusDistractingMode
            ? Visibility.Visible : Visibility.Collapsed;
        FocusCategoryChoices.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
        FocusApplicationLabel.Content = allowed ? "Allowed applications" : "Distracting applications";
        FocusStatus.Text = "";
        RefreshFocusChoices();
    }

    private void RefreshFocusChoices()
    {
        if (focusTimer.IsActive || FocusChoices.Visibility != Visibility.Visible)
        {
            return;
        }

        try
        {
            UpdateFocusChoices(FocusApplications, ReadKnownApplications()
                .Where(name => !IsExcludedFromTracking(name) && !StringComparer.OrdinalIgnoreCase.Equals(name, lockInProcessName)));
            UpdateFocusChoices(FocusCategories, DefaultCategories
                .Concat(applicationClassifications.Values.Select(value => value.Category).OfType<string>()));
            FocusChoicesStatus.Text = FocusApplications.Items.Count == 0
                ? "Use an app while tracking is active to add it to the list."
                : "";
        }
        catch (SqliteException)
        {
            FocusChoicesStatus.Text = "Could not refresh the application list.";
        }
    }

    private static void UpdateFocusChoices(ListBox list, IEnumerable<string> choices)
    {
        StringComparer comparer = StringComparer.OrdinalIgnoreCase;
        string[] names = choices.Distinct(comparer).OrderBy(name => name, comparer).ToArray();
        if (list.ItemsSource is IEnumerable<string> current && current.SequenceEqual(names, comparer))
        {
            return;
        }

        var selected = new HashSet<string>(list.SelectedItems.Cast<string>(), comparer);
        list.ItemsSource = names;
        foreach (string name in names.Where(selected.Contains))
        {
            list.SelectedItems.Add(name);
        }
    }

    private void StartFocusSession(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(FocusMinutes.Text, out int minutes) || minutes is < 1 or > 1440)
        {
            FocusStatus.Text = "Enter a whole number from 1 to 1440.";
            return;
        }

        bool onlySelected = FocusReminderMode.SelectedItem == FocusAllowedMode;
        bool hasReminders = onlySelected || FocusReminderMode.SelectedItem == FocusDistractingMode;
        if (hasReminders && FocusApplications.SelectedItems.Count == 0 &&
            (!onlySelected || FocusCategories.SelectedItems.Count == 0))
        {
            FocusStatus.Text = onlySelected ? "Select an allowed application or category."
                : "Select an application to get reminders about.";
            return;
        }

        focusReminders = hasReminders ? new FocusReminderRules(onlySelected, FocusApplications.SelectedItems.Cast<string>(),
            onlySelected ? FocusCategories.SelectedItems.Cast<string>() : []) : null;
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
        if (CollectFinishedFocusSession())
        {
            FlushFocusSessions();
        }
        if (!CanRefreshDashboard || !FocusTab.IsSelected)
        {
            return;
        }

        FocusCountdown.Text = FormatDuration(TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds)));
        FocusSetup.IsEnabled = !focusTimer.IsActive;
        FocusChoices.IsEnabled = !focusTimer.IsActive;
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
        FocusSaveStatus.Text = pendingFocusSessions.Count > 0 ? "Could not save the session. LOCK.IN will retry." : "";
    }

    private bool CollectFinishedFocusSession()
    {
        if (focusTimer.TakeResult() is FocusSessionResult result)
        {
            pendingFocusSessions.Enqueue(result);
            return true;
        }
        return false;
    }

    private bool FlushFocusSessions()
    {
        lastFocusSaveAttempt = TimeProvider.System.GetTimestamp();
        try
        {
            while (pendingFocusSessions.TryPeek(out FocusSessionResult? session))
            {
                sessionStore.SaveFocusSession(session);
                pendingFocusSessions.Dequeue();
            }
        }
        catch (SqliteException)
        {
            FocusSaveStatus.Text = "Could not save the session. LOCK.IN will retry.";
            return false;
        }

        FocusSaveStatus.Text = "";
        if (CanRefreshDashboard && FocusHistoryTab.IsSelected)
        {
            RefreshFocusHistory();
        }
        return true;
    }

    private void RefreshFocusHistory()
    {
        try
        {
            FocusHistory history = sessionStore.ReadFocusHistory(VisibleHistoryLimit);
            FocusHistorySummary.Text = $"{history.Completed} of {history.Total} sessions completed";
            FocusCompletedTime.Text = $"Time in completed sessions: {FormatDuration(history.CompletedTime)}";
            FocusSessionHistory.ItemsSource = history.Sessions.Select(session => new FocusHistoryRow(
                session.StartedAt.ToLocalTime().ToString("g"), FormatDuration(session.Planned),
                FormatDuration(session.Elapsed), session.Completed ? "Completed" : "Ended early")).ToArray();
            FocusHistoryStatus.Text = history.Total == 0 ? "No focus sessions yet."
                : pendingFocusSessions.Count > 0 ? "Waiting to save a recent session." : "";
        }
        catch (SqliteException)
        {
            FocusHistoryStatus.Text = "Could not load focus session history.";
        }
    }

    private sealed record FocusHistoryRow(string Started, string Planned, string Elapsed, string Outcome);

    private void CheckFocusReminder(OpenApplications applications)
    {
        if (focusTimer.State != FocusTimerState.Running || focusReminders is null)
        {
            return;
        }

        string? foreground = applications.ForegroundProcessName;
        if (foreground is not null &&
            (!applications.ProcessNames.Contains(foreground) || StringComparer.OrdinalIgnoreCase.Equals(foreground, lockInProcessName)))
        {
            foreground = null;
        }

        string? category = foreground is null ? null : applicationClassifications.GetValueOrDefault(foreground).Category;
        if (focusReminders.Observe(foreground, category))
        {
            FocusReminder?.Invoke($"{foreground} is outside your focus plan.");
        }
    }
}
