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
    internal event Action<IReadOnlyList<LimitNotification>>? DailyLimitAlerts;

    private void CheckDailyLimitAlerts()
    {
        if (DailyLimitAlerts is not { } notify)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        var messages = new List<LimitNotification>();
        try
        {
            Dictionary<string, ApplicationLimit> limits = sessionStore.ReadApplicationLimits(today);
            if (limits.Count == 0)
            {
                return;
            }

            PeriodUsage usage = sessionStore.ReadUsage(today, today.AddDays(1), TimeZoneInfo.Local);
            foreach (ApplicationUsage app in usage.Applications)
            {
                if (!limits.TryGetValue(app.Name, out ApplicationLimit limit) || limit.IsPaused || IsExcludedFromTracking(app.Name))
                {
                    continue;
                }

                var progress = new DailyLimitProgress(TimeSpan.FromMinutes(limit.EffectiveMinutes), app.Estimated.GetValueOrDefault());
                DailyLimitAlertLevel level = progress.AlertLevel;
                if (sessionStore.RecordDailyLimitAlert(app.Name, today, level))
                {
                    bool reached = level == DailyLimitAlertLevel.Reached;
                    messages.Add(new(app.Name, today, limit.EffectiveMinutes, reached,
                        reached && sessionStore.CanQuickExtendLimit(app.Name, today, limit)));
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
            Dictionary<string, ApplicationLimit> limits = sessionStore.ReadApplicationLimits(today);
            var usage = limits.Count == 0
                ? new Dictionary<string, TimeSpan?>(StringComparer.OrdinalIgnoreCase)
                : sessionStore.ReadUsage(today, today.AddDays(1), TimeZoneInfo.Local).Applications
                    .ToDictionary(app => app.Name, app => app.Estimated, StringComparer.OrdinalIgnoreCase);
            LimitRow[] rows = ReadKnownApplications()
                .Concat(limits.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new LimitRow(name, limits.TryGetValue(name, out ApplicationLimit limit) ? limit : null))
                .ToArray();

            if (LimitApplications.ItemsSource is LimitRow[] current &&
                current.Select(row => (row.Application, row.Limit))
                    .SequenceEqual(rows.Select(row => (row.Application, row.Limit))))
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
                row.UpdateProgress(row.Limit is ApplicationLimit limit
                    ? new DailyLimitProgress(TimeSpan.FromMinutes(limit.EffectiveMinutes), usage.GetValueOrDefault(row.Application) ?? TimeSpan.Zero)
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
        ExtendLimitButton.IsEnabled = row?.Limit is ApplicationLimit limit &&
            limit.EffectiveMinutes < SessionStore.MaximumDailyLimitMinutes;
        PauseLimitButton.IsEnabled = row?.Limit is not null;
        PauseLimitButton.Content = row?.Limit?.IsPaused == true ? "Resume limit" : "Pause for today";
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

    private void ExtendLimit(object sender, RoutedEventArgs e) => ChangeTodayLimit(extend: true);

    private void ToggleLimitPause(object sender, RoutedEventArgs e) => ChangeTodayLimit(extend: false);

    private void ChangeTodayLimit(bool extend)
    {
        if (LimitApplications.SelectedItem is not LimitRow row)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        try
        {
            if (!sessionStore.ReadApplicationLimits(today).TryGetValue(row.Application, out ApplicationLimit limit))
            {
                RefreshLimits();
                return;
            }

            int added = extend ? Math.Min(SessionStore.QuickExtensionMinutes,
                SessionStore.MaximumDailyLimitMinutes - limit.EffectiveMinutes) : 0;
            bool paused = extend ? limit.IsPaused : !limit.IsPaused;
            sessionStore.SetApplicationLimitOverride(row.Application, today, limit.ExtraMinutes + added, paused);
            if (RefreshLimits())
            {
                LimitStatus.Text = extend ? $"Added {added} minute(s) to today's limit."
                    : paused ? "Limit paused for today." : "Daily limit resumed.";
            }
        }
        catch (SqliteException)
        {
            LimitStatus.Text = "Could not change today's limit.";
        }
    }

    internal string? ApplyQuickExtension(LimitNotification notification)
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        try
        {
            if (notification.Day != today || IsExcludedFromTracking(notification.Application) ||
                !sessionStore.TryQuickExtendLimit(notification.Application, today, notification.LimitMinutes))
            {
                return "This extension is no longer available.";
            }

            if (CanRefreshLimits)
            {
                RefreshLimits();
            }
            return null;
        }
        catch (SqliteException)
        {
            return "Could not save the extension. Try again.";
        }
    }

    private sealed class LimitRow(string application, ApplicationLimit? limit) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Application { get; } = application;
        public ApplicationLimit? Limit { get; } = limit;
        public int? DailyMinutes => Limit?.DailyMinutes;
        public string TodayLimit => Limit is not ApplicationLimit value ? "—"
            : value.IsPaused ? "Paused" : $"{value.EffectiveMinutes} min";
        public DailyLimitProgress? Progress { get; private set; }
        public string UsedToday => Progress is DailyLimitProgress progress ? FormatDuration(progress.Used) : "—";
        public string RemainingToday => ProgressVisibility == Visibility.Visible && Progress is DailyLimitProgress progress
            ? FormatDuration(progress.Remaining) : "—";
        public Visibility ProgressVisibility => Progress.HasValue && Limit?.IsPaused == false ? Visibility.Visible : Visibility.Collapsed;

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

internal sealed record LimitNotification(string Application, DateOnly Day, int LimitMinutes, bool Reached, bool CanExtend)
{
    public string Message => Reached ? $"{Application} reached its daily limit."
        : $"{Application} is close to its daily limit.";
}
