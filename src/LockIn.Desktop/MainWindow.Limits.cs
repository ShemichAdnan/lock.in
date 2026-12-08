using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private DateOnly? displayedLimitDate;
    internal event Action<IReadOnlyList<string>>? DailyLimitAlerts;

    private void CheckDailyLimitAlerts()
    {
        if (DailyLimitAlerts is not { } notify)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        var messages = new List<string>();
        try
        {
            Dictionary<string, int> limits = sessionStore.ReadApplicationLimits();
            if (limits.Count == 0)
            {
                return;
            }

            PeriodUsage usage = sessionStore.ReadUsage(today, today.AddDays(1), TimeZoneInfo.Local);
            foreach (ApplicationUsage app in usage.Applications)
            {
                if (!limits.TryGetValue(app.Name, out int minutes) || IsExcludedFromTracking(app.Name))
                {
                    continue;
                }

                var progress = new DailyLimitProgress(TimeSpan.FromMinutes(minutes), app.Estimated.GetValueOrDefault());
                DailyLimitAlertLevel level = progress.AlertLevel;
                if (sessionStore.RecordDailyLimitAlert(app.Name, today, level))
                {
                    messages.Add(level == DailyLimitAlertLevel.Reached
                        ? $"{app.Name} reached its daily limit."
                        : $"{app.Name} is close to its daily limit.");
                }
            }
        }
        catch (SqliteException)
        {
            // The next successful activity save will retry any unrecorded alerts.
        }

        if (messages.Count > 0)
        {
            notify(messages);
        }
    }

    private bool RefreshLimits()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        displayedLimitDate = today;
        try
        {
            Dictionary<string, int> limits = sessionStore.ReadApplicationLimits();
            var usage = limits.Count == 0
                ? new Dictionary<string, TimeSpan?>(StringComparer.OrdinalIgnoreCase)
                : sessionStore.ReadUsage(today, today.AddDays(1), TimeZoneInfo.Local).Applications
                    .ToDictionary(app => app.Name, app => app.Estimated, StringComparer.OrdinalIgnoreCase);
            LimitRow[] rows = ReadKnownApplications()
                .Concat(limits.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new LimitRow(name, limits.TryGetValue(name, out int minutes) ? minutes : null))
                .ToArray();

            if (LimitApplications.ItemsSource is LimitRow[] current &&
                current.Select(row => (row.Application, row.DailyMinutes))
                    .SequenceEqual(rows.Select(row => (row.Application, row.DailyMinutes))))
            {
                rows = current;
            }
            else
            {
                var selection = LimitApplications.SelectedItem as LimitRow;
                string draft = DailyLimitMinutes.Text;
                LimitApplications.ItemsSource = rows;
                if (selection is not null)
                {
                    LimitApplications.SelectedItem = rows.FirstOrDefault(row =>
                        StringComparer.OrdinalIgnoreCase.Equals(row.Application, selection.Application));
                    if (LimitApplications.SelectedItem is not null)
                    {
                        DailyLimitMinutes.Text = draft;
                    }
                }
            }

            foreach (LimitRow row in rows)
            {
                row.UpdateProgress(row.DailyMinutes is int minutes
                    ? new DailyLimitProgress(TimeSpan.FromMinutes(minutes), usage.GetValueOrDefault(row.Application) ?? TimeSpan.Zero)
                    : null);
            }
            LimitLoadStatus.Text = rows.Length == 0 ? "No tracked applications yet." : "";
            return true;
        }
        catch (SqliteException)
        {
            LimitLoadStatus.Text = "Could not refresh daily limits. Displayed values may be out of date.";
            return false;
        }
    }

    private void LimitApplicationChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = LimitApplications.SelectedItem as LimitRow;
        DailyLimitMinutes.IsEnabled = row is not null;
        SaveLimitButton.IsEnabled = row is not null;
        DailyLimitMinutes.Text = row?.DailyMinutes?.ToString(CultureInfo.CurrentCulture) ?? "";
        LimitStatus.Text = "";
    }

    private void SaveLimit(object sender, RoutedEventArgs e)
    {
        if (LimitApplications.SelectedItem is not LimitRow row)
        {
            return;
        }

        string text = DailyLimitMinutes.Text.Trim();
        int? minutes = null;
        if (text.Length > 0)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out int value) ||
                value is < 1 or > SessionStore.MaximumDailyLimitMinutes)
            {
                LimitStatus.Text = "Enter a whole number from 1 to 1440.";
                return;
            }
            minutes = value;
        }

        try
        {
            sessionStore.SetApplicationLimit(row.Application, minutes);
            DailyLimitMinutes.Text = minutes?.ToString(CultureInfo.CurrentCulture) ?? "";
            if (RefreshLimits())
            {
                LimitStatus.Text = minutes is null ? "Daily limit removed." : "Daily limit saved.";
            }
        }
        catch (SqliteException)
        {
            LimitStatus.Text = "Could not save the daily limit.";
        }
    }

    private sealed class LimitRow(string application, int? dailyMinutes) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Application { get; } = application;
        public int? DailyMinutes { get; } = dailyMinutes;
        public DailyLimitProgress? Progress { get; private set; }
        public string UsedToday => Progress is DailyLimitProgress progress ? FormatDuration(progress.Used) : "—";
        public string RemainingToday => Progress is DailyLimitProgress progress ? FormatDuration(progress.Remaining) : "—";
        public Visibility ProgressVisibility => Progress.HasValue ? Visibility.Visible : Visibility.Collapsed;

        public void UpdateProgress(DailyLimitProgress? progress)
        {
            if (Progress == progress)
            {
                return;
            }
            Progress = progress;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }
}
