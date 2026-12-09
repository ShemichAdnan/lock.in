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
    private LimitScope CurrentLimitScope => ShowCategoryLimits.IsChecked == true ? LimitScope.Category : LimitScope.Application;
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
            Dictionary<string, ApplicationLimit> categoryLimits = sessionStore.ReadApplicationLimits(today, LimitScope.Category);
            if (limits.Count == 0 && categoryLimits.Count == 0)
            {
                return;
            }

            PeriodUsage usage = sessionStore.ReadUsage(today, today.AddDays(1), TimeZoneInfo.Local);
            if (categoryLimits.Count > 0)
            {
                foreach (var (name, used) in GetCategoryUsage(usage.Applications, applicationClassifications))
                {
                    if (categoryLimits.TryGetValue(name, out ApplicationLimit limit))
                    {
                        AddLimitAlert(messages, LimitScope.Category, name, today, limit, used);
                    }
                }
            }
            foreach (ApplicationUsage app in usage.Applications)
            {
                if (limits.TryGetValue(app.Name, out ApplicationLimit limit) && !IsExcludedFromTracking(app.Name))
                {
                    AddLimitAlert(messages, LimitScope.Application, app.Name, today, limit, app.Estimated.GetValueOrDefault());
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

    private void AddLimitAlert(List<LimitNotification> messages, LimitScope scope, string name, DateOnly day,
        ApplicationLimit limit, TimeSpan used)
    {
        if (limit.IsPaused)
        {
            return;
        }
        var progress = new DailyLimitProgress(TimeSpan.FromMinutes(limit.EffectiveMinutes), used);
        if (sessionStore.RecordDailyLimitAlert(name, day, progress.AlertLevel, scope))
        {
            bool reached = progress.AlertLevel == DailyLimitAlertLevel.Reached;
            messages.Add(new(scope, name, day, limit.EffectiveMinutes, reached,
                reached && sessionStore.CanQuickExtendLimit(name, day, limit, scope)));
        }
    }

    internal static Dictionary<string, TimeSpan> GetCategoryUsage(IEnumerable<ApplicationUsage> applications,
        IReadOnlyDictionary<string, ApplicationClassification> classifications)
    {
        var totals = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
        foreach (ApplicationUsage app in applications)
        {
            if (classifications.GetValueOrDefault(app.Name).Category is string category && app.Estimated is TimeSpan estimated)
            {
                totals[category] = totals.GetValueOrDefault(category) + estimated;
            }
        }
        return totals;
    }

    private void LimitScopeChanged(object sender, RoutedEventArgs e)
    {
        LimitApplications.ItemsSource = null;
        LimitNameColumn.Header = CurrentLimitScope == LimitScope.Category ? "Category" : "Application";
        RefreshLimits();
    }

    private bool RefreshLimits()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        displayedLimitDate = today;
        try
        {
            LimitScope scope = CurrentLimitScope;
            Dictionary<string, ApplicationLimit> limits = sessionStore.ReadApplicationLimits(today, scope);
            IReadOnlyList<ApplicationUsage> applications = limits.Count == 0 ? []
                : sessionStore.ReadUsage(today, today.AddDays(1), TimeZoneInfo.Local).Applications;
            var usage = scope == LimitScope.Category ? GetCategoryUsage(applications, applicationClassifications)
                : applications.ToDictionary(app => app.Name, app => app.Estimated.GetValueOrDefault(), StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> names = scope == LimitScope.Category
                ? DefaultCategories.Concat(applicationClassifications.Values.Select(value => value.Category).OfType<string>())
                : ReadKnownApplications();
            LimitRow[] rows = names
                .Concat(limits.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new LimitRow(name, limits.TryGetValue(name, out ApplicationLimit limit) ? limit : null))
                .ToArray();

            if (LimitApplications.ItemsSource is LimitRow[] current &&
                current.Select(row => (row.Name, row.Limit))
                    .SequenceEqual(rows.Select(row => (row.Name, row.Limit))))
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
                        StringComparer.OrdinalIgnoreCase.Equals(row.Name, selection.Name));
                    if (LimitApplications.SelectedItem is not null)
                    {
                        DailyLimitMinutes.Text = draft;
                    }
                }
            }

            foreach (LimitRow row in rows)
            {
                row.UpdateProgress(row.Limit is ApplicationLimit limit
                    ? new DailyLimitProgress(TimeSpan.FromMinutes(limit.EffectiveMinutes), usage.GetValueOrDefault(row.Name))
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
            sessionStore.SetApplicationLimit(row.Name, minutes, CurrentLimitScope);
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
            LimitScope scope = CurrentLimitScope;
            if (!sessionStore.ReadApplicationLimits(today, scope).TryGetValue(row.Name, out ApplicationLimit limit))
            {
                RefreshLimits();
                return;
            }

            int added = extend ? Math.Min(SessionStore.QuickExtensionMinutes,
                SessionStore.MaximumDailyLimitMinutes - limit.EffectiveMinutes) : 0;
            bool paused = extend ? limit.IsPaused : !limit.IsPaused;
            sessionStore.SetApplicationLimitOverride(row.Name, today, limit.ExtraMinutes + added, paused, scope);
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
            if (notification.Day != today ||
                (notification.Scope == LimitScope.Application && IsExcludedFromTracking(notification.Name)) ||
                !sessionStore.TryQuickExtendLimit(notification.Name, today, notification.LimitMinutes, notification.Scope))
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

    private sealed class LimitRow(string name, ApplicationLimit? limit) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Name { get; } = name;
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

internal sealed record LimitNotification(LimitScope Scope, string Name, DateOnly Day, int LimitMinutes, bool Reached, bool CanExtend)
{
    public string Message
    {
        get
        {
            string target = Scope == LimitScope.Category ? $"Category: {Name}" : Name;
            return Reached ? $"{target} reached its daily limit." : $"{target} is close to its daily limit.";
        }
    }
}
