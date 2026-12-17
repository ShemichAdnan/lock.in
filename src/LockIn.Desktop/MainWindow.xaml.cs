using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Threading;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow : Window
{
    private const int VisibleHistoryLimit = 50;
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(5);
    private static readonly string[] DefaultCategories = ["Development", "Gaming", "Communication", "Browsing", "Other"];
    private readonly SessionStore sessionStore;
    private readonly ActivitySessionTracker sessionTracker = new(new WindowsAwakeClock());
    private readonly MediaActivityReader mediaReader = new();
    private readonly TimeSpan previousEstimated;
    private readonly TimeSpan previousIdle;
    private readonly Dictionary<string, ApplicationClassification> applicationClassifications;
    private readonly List<CategoryApplicationRow> categoryApplications = [];
    private readonly ListCollectionView categoryView;
    private readonly List<ApplicationSession> pendingSessions = [];
    private readonly Queue<ApplicationSession> recentSessions = new();
    private readonly DispatcherTimer activityTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1)
    };
    private long lastSaveAttempt = TimeProvider.System.GetTimestamp();
    private WindowsActivityMonitor? windowsMonitor;
    private bool manuallyPaused;
    private bool trackingPaused;
    private bool checkpointNeedsRetry;
    private IReadOnlyList<ApplicationSession> openSessions = [];
    private string? foregroundProcessName;
    private bool? mediaAvailable;
    private DateOnly? displayedUsageDate;

    private bool CanRefreshDashboard => IsVisible && WindowState != WindowState.Minimized;
    private bool CanRefreshLive => CanRefreshDashboard && LiveTab.IsSelected;
    private bool CanRefreshUsage => CanRefreshDashboard && (TodayTab.IsSelected || WeekTab.IsSelected || MonthTab.IsSelected);
    private bool CanRefreshCategories => CanRefreshDashboard && CategoriesTab.IsSelected;
    private bool CanRefreshLimits => CanRefreshDashboard && LimitsTab.IsSelected;

    internal MainWindow(SessionStore sessionStore)
    {
        InitializeComponent();
        this.sessionStore = sessionStore;
        (previousEstimated, previousIdle) = sessionStore.ReadTotals();
        applicationClassifications = sessionStore.ReadApplicationClassifications();
        TodayTab.Content = new UsageReport();
        WeekTab.Content = new UsageReport();
        MonthTab.Content = new UsageReport();
        TimelineDate.SelectedDate = DateTime.Today;
        TimelineDate.DisplayDateEnd = DateTime.Today;
        categoryView = new(categoryApplications) { Filter = MatchesCategorySearch };
        CategoryApplications.ItemsSource = categoryView;
        CategoryName.ItemsSource = DefaultCategories;
        RefreshCategoryFilters();
        CategorySearch.TextChanged += (_, _) => RefreshCategoryResults();

        foreach (ApplicationSession session in sessionStore.ReadRecent(VisibleHistoryLimit).Reverse())
        {
            recentSessions.Enqueue(session);
        }

        IsVisibleChanged += (_, _) => RefreshDashboard();
        StateChanged += (_, _) => RefreshDashboard();
        DashboardTabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == DashboardTabs)
            {
                RefreshDashboard();
            }
        };
        activityTimer.Tick += RefreshApplications;
    }

    internal bool ToggleManualPause()
    {
        manuallyPaused = !manuallyPaused;
        UpdateTrackingState(this, EventArgs.Empty);
        return manuallyPaused;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint handle = new WindowInteropHelper(this).Handle;
        if (HwndSource.FromHwnd(handle) is HwndSource source)
        {
            windowsMonitor = new(source);
            windowsMonitor.PauseChanged += UpdateTrackingState;
        }

        UpdateTrackingState(this, EventArgs.Empty);
        activityTimer.Start();
        _ = mediaReader.ConnectAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        activityTimer.Stop();
        activityTimer.Tick -= RefreshApplications;
        if (windowsMonitor is not null)
        {
            windowsMonitor.PauseChanged -= UpdateTrackingState;
            windowsMonitor.Dispose();
        }

        pendingSessions.AddRange(sessionTracker.Finish());
        focusTimer.Stop();
        CollectFinishedFocusSession();
        bool focusSaved = pendingFocusSessions.Count == 0 || FlushFocusSessions();
        bool activitySaved = SaveCheckpoint([]);
        if (!focusSaved || !activitySaved)
        {
            MessageBox.Show("The last recorded sessions could not be saved.",
                "LOCK.IN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        base.OnClosed(e);
    }

    private void RefreshApplications(object? sender, EventArgs e)
    {
        if (focusTimer.State == FocusTimerState.Running)
        {
            RefreshFocusTimer();
        }
        if (pendingFocusSessions.Count > 0 && TimeProvider.System.GetElapsedTime(lastFocusSaveAttempt) >= SaveInterval)
        {
            FlushFocusSessions();
        }

        if (CanRefreshUsage && displayedUsageDate != DateOnly.FromDateTime(DateTime.Today))
        {
            RenderUsage();
        }
        else if (CanRefreshLimits && displayedLimitDate != DateOnly.FromDateTime(DateTime.Today))
        {
            RefreshLimits();
        }

        if (windowsMonitor?.HasSessionNotifications != true)
        {
            windowsMonitor?.RetrySessionRegistration();
            UpdateTrackingState(this, EventArgs.Empty);
        }

        if (trackingPaused)
        {
            if (checkpointNeedsRetry && CheckpointIsDue())
            {
                SaveCheckpoint([]);
            }
            return;
        }

        OpenApplications? applications = ApplicationWindowReader.Read(IsExcludedFromTracking);
        if (applications is null)
        {
            return;
        }

        MediaActivity media = mediaReader.Read(applications.ProcessNames);
        ActivitySnapshot snapshot = sessionTracker.Observe(new(applications, media, InputIdleReader.ReadIdleDuration()));
        openSessions = snapshot.Open;
        foregroundProcessName = applications.ForegroundProcessName;
        mediaAvailable = media.IsAvailable;
        AddToHistory(snapshot.Completed);

        if (CanRefreshLive)
        {
            RenderLiveActivity();
        }

        if (CheckpointIsDue() && SaveCheckpoint(snapshot.Open))
        {
            CheckDailyLimitAlerts();
        }
        CheckFocusReminder(applications);
    }

    private bool IsExcludedFromTracking(string name) => applicationClassifications.GetValueOrDefault(name).IsExcluded;

    private void UpdateTrackingState(object? sender, EventArgs e)
    {
        WindowsPauseReason reasons = windowsMonitor?.PauseReasons ?? WindowsPauseReason.None;
        bool wasPaused = trackingPaused;
        trackingPaused = manuallyPaused || reasons != WindowsPauseReason.None;

        if (trackingPaused && !wasPaused)
        {
            openSessions = [];
            foregroundProcessName = null;
            mediaAvailable = null;
            AddToHistory(sessionTracker.Finish());
            SaveCheckpoint([]);

            if (CanRefreshLive)
            {
                RenderLiveActivity();
            }
        }

        if (CanRefreshLive)
        {
            RenderTrackingStatus();
        }
    }

    private void AddToHistory(IReadOnlyList<ApplicationSession> completed)
    {
        foreach (ApplicationSession session in completed)
        {
            pendingSessions.Add(session);
            recentSessions.Enqueue(session);
            if (recentSessions.Count > VisibleHistoryLimit)
            {
                recentSessions.Dequeue();
            }
        }

        if (completed.Count > 0 && CanRefreshLive)
        {
            RenderRecentSessions();
        }
    }

    private bool CheckpointIsDue() => TimeProvider.System.GetElapsedTime(lastSaveAttempt) >= SaveInterval;

    private bool SaveCheckpoint(IEnumerable<ApplicationSession> openSessions)
    {
        lastSaveAttempt = TimeProvider.System.GetTimestamp();
        try
        {
            sessionStore.Save(pendingSessions.Concat(openSessions), sessionTracker.RunId, sessionTracker.IdleDuration,
                sessionTracker.PendingHourlyUsage, sessionTracker.PendingFocusSwitches, sessionTracker.PendingSegments.Values);
            sessionTracker.PendingHourlyUsage.Clear();
            sessionTracker.PendingFocusSwitches.Clear();
            sessionTracker.PendingSegments.Clear();
            pendingSessions.Clear();
            SetCheckpointStatus(needsRetry: false);
            if (CanRefreshUsage)
            {
                RenderUsage();
            }
            else if (CanRefreshCategories)
            {
                RefreshCategories();
            }
            else if (CanRefreshLimits)
            {
                RefreshLimits();
            }
            else if (CanRefreshDashboard && FocusTab.IsSelected)
            {
                RefreshFocusChoices();
            }
            else if (CanRefreshDashboard && TimelineTab.IsSelected && SelectedTimelineDate == DateOnly.FromDateTime(DateTime.Today))
            {
                RefreshTimeline();
            }
            else if (CanRefreshDashboard && WeeklySummaryTab.IsSelected &&
                weeklySummaryStart == LocalDay.StartOfWeek(DateOnly.FromDateTime(DateTime.Today)))
            {
                RefreshWeeklySummary();
            }
            return true;
        }
        catch (SqliteException)
        {
            SetCheckpointStatus(needsRetry: true);
            return false;
        }
    }

    private void SetCheckpointStatus(bool needsRetry)
    {
        checkpointNeedsRetry = needsRetry;
        if (CanRefreshDashboard)
        {
            RenderSavingStatus();
        }
    }

    private void RefreshDashboard()
    {
        if (!CanRefreshDashboard)
        {
            return;
        }

        if (CanRefreshUsage)
        {
            RenderUsage();
        }
        else if (CanRefreshCategories)
        {
            RefreshCategories();
        }
        else if (CanRefreshLimits)
        {
            RefreshLimits();
        }
        else if (FocusTab.IsSelected)
        {
            RefreshFocusChoices();
            RefreshFocusTimer();
        }
        else if (FocusHistoryTab.IsSelected)
        {
            RefreshFocusHistory();
        }
        else if (TimelineTab.IsSelected)
        {
            TimelineDate.DisplayDateEnd = DateTime.Today;
            RefreshTimeline();
        }
        else if (WeeklySummaryTab.IsSelected)
        {
            RefreshWeeklySummary();
        }
        else if (CanRefreshLive)
        {
            RenderLiveActivity();
            RenderRecentSessions();
            RenderTrackingStatus();
        }
        RenderSavingStatus();
    }

    private void RenderUsage()
    {
        DateOnly date = DateOnly.FromDateTime(DateTime.Today);
        displayedUsageDate = date;
        var tab = (TabItem)DashboardTabs.SelectedItem;
        var report = (UsageReport)tab.Content;
        DateOnly firstDay;
        DateOnly endExclusive;
        DateOnly previousStart;
        string previousLabel;
        string dateLabel;
        string period;
        if (tab == MonthTab)
        {
            firstDay = LocalDay.StartOfMonth(date);
            endExclusive = firstDay.AddMonths(1);
            dateLabel = firstDay.ToString("Y");
            period = "this month";
            previousStart = firstDay.AddMonths(-1);
            previousLabel = previousStart.ToString("Y");
        }
        else if (tab == WeekTab)
        {
            firstDay = LocalDay.StartOfWeek(date);
            endExclusive = firstDay.AddDays(7);
            dateLabel = $"{firstDay:d} – {endExclusive.AddDays(-1):d}";
            period = "this week";
            previousStart = firstDay.AddDays(-7);
            previousLabel = $"{previousStart:d} to {firstDay.AddDays(-1):d}";
        }
        else
        {
            firstDay = date;
            endExclusive = date.AddDays(1);
            dateLabel = date.ToString("D");
            period = "today";
            previousStart = firstDay.AddDays(-1);
            previousLabel = previousStart.ToString("D");
        }

        try
        {
            PeriodUsage usage = sessionStore.ReadUsage(firstDay, endExclusive, TimeZoneInfo.Local);
            PeriodUsage previous = sessionStore.ReadUsage(previousStart, firstDay, TimeZoneInfo.Local);
            string comparison = FormatUsageComparison(usage, previous, previousLabel);
            var peak = sessionStore.ReadPeakHour(firstDay, endExclusive);
            long? switches = sessionStore.ReadFocusSwitches(firstDay, endExclusive);
            string switchSummary = switches is long count
                ? $"App switches: {count:N0}"
                : "App switches: No recorded data yet";
            string peakHour = peak is { } busiest
                ? $"Most active hour: {busiest.Hour:00}:00–{(busiest.Hour + 1) % 24:00}:00 · {FormatDuration(busiest.Estimated)}"
                : "Most active hour: No hourly data yet";
            string total = $"Total estimated use {period}   {FormatDuration(usage.Estimated)}";
            UsageRow[] rows = usage.Applications
                .Select(app =>
                {
                    ApplicationClassification classification = applicationClassifications.GetValueOrDefault(app.Name);
                    return new UsageRow(app.Name, classification.Category, classification.ProductivityLabel,
                        FormatDuration(app.Open), app.Estimated is TimeSpan estimated ? FormatDuration(estimated) : "—",
                        app.AverageSession is TimeSpan average ? FormatDuration(average) : "—");
                })
                .ToArray();
            string status = rows.Length == 0
                ? $"No activity saved for {period} yet."
                : usage.HasIncompleteEstimates
                    ? "Some saved sessions have no estimate for this period and are excluded from the estimated total."
                    : "";
            CategoryUsageRow[] categories = usage.Applications
                .GroupBy(app => applicationClassifications.GetValueOrDefault(app.Name).Category, StringComparer.OrdinalIgnoreCase)
                .Select(group => (Category: group.Key, Estimated: group.Any(app => app.Estimated.HasValue)
                    ? TimeSpan.FromTicks(group.Sum(app => app.Estimated?.Ticks ?? 0))
                    : (TimeSpan?)null))
                .OrderByDescending(group => group.Estimated)
                .ThenBy(group => group.Category ?? "Uncategorized", StringComparer.OrdinalIgnoreCase)
                .Select(group => new CategoryUsageRow(group.Category,
                    group.Estimated is TimeSpan estimated ? FormatDuration(estimated) : "—"))
                .ToArray();
            report.Update(new UsageSummary(dateLabel, total, rows, categories, status, comparison, peakHour, switchSummary,
                FormatAverageSession(usage)), BuildCategoryFilters());
        }
        catch (SqliteException)
        {
            report.Update(new UsageSummary(dateLabel, "", [], [], "Could not load activity for this period."), BuildCategoryFilters());
        }
    }

    private void RefreshCategories()
    {
        try
        {
            CategoryApplicationRow[] applications = ReadKnownApplications()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new CategoryApplicationRow(name, applicationClassifications.GetValueOrDefault(name)))
                .ToArray();
            if (!categoryApplications.SequenceEqual(applications))
            {
                categoryApplications.Clear();
                categoryApplications.AddRange(applications);
                RefreshCategoryResults();
            }
            else
            {
                RenderCategoryResultStatus();
            }
        }
        catch (SqliteException)
        {
            CategoryResults.Text = "Could not load tracked applications.";
        }
    }

    private IEnumerable<string> ReadKnownApplications() => sessionStore.ReadTrackedApplications()
        .Concat(openSessions.Select(session => session.ProcessName))
        .Concat(pendingSessions.Select(session => session.ProcessName));

    private void RefreshCategoryFilters()
    {
        CategoryFilterOption? previous = CategoryFilter.SelectedItem as CategoryFilterOption;
        CategoryFilterOption[] options = BuildCategoryFilters(includeTrackingStatus: true);
        CategoryFilter.SelectionChanged -= CategoryFilterChanged;
        CategoryFilter.ItemsSource = options;
        CategoryFilter.SelectedItem = FindCategoryFilter(options, previous);
        CategoryFilter.SelectionChanged += CategoryFilterChanged;
    }

    private CategoryFilterOption[] BuildCategoryFilters(bool includeTrackingStatus = false)
    {
        var options = new List<CategoryFilterOption>
        {
            new(includeTrackingStatus ? "All applications" : "All categories"),
            new("Without a category", Kind: CategoryFilterKind.Uncategorized)
        };
        if (includeTrackingStatus)
        {
            options.Add(new("Excluded from tracking", Kind: CategoryFilterKind.Excluded));
        }
        options.AddRange(DefaultCategories.Concat(applicationClassifications.Values.Select(value => value.Category).OfType<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(name => new CategoryFilterOption($"Category: {name}", name)));
        return options.ToArray();
    }

    private static CategoryFilterOption FindCategoryFilter(
        IReadOnlyList<CategoryFilterOption> options, CategoryFilterOption? previous) =>
        options.FirstOrDefault(option => previous is not null && option.Kind == previous.Kind &&
            StringComparer.OrdinalIgnoreCase.Equals(option.Category, previous.Category)) ?? options[0];

    private void CategoryFilterChanged(object sender, SelectionChangedEventArgs e) => RefreshCategoryResults();

    private bool MatchesCategorySearch(object item)
    {
        var row = (CategoryApplicationRow)item;
        return MatchesApplication(row.Application, CategorySearch.Text, row.Category, CategoryFilter.SelectedItem as CategoryFilterOption,
            row.Classification.IsExcluded);
    }

    private static bool MatchesApplication(string application, string search, string? category, CategoryFilterOption? filter,
        bool isExcluded = false) =>
        application.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) && (filter switch
        {
            { Kind: CategoryFilterKind.Uncategorized } => category is null,
            { Kind: CategoryFilterKind.Excluded } => isExcluded,
            { Category: string name } => StringComparer.OrdinalIgnoreCase.Equals(category, name),
            _ => true
        });

    private void RefreshCategoryResults()
    {
        var selection = CategoryApplications.SelectedItem as CategoryApplicationRow;
        string draft = CategoryName.Text;
        string labelDraft = ProductivityLabel.Text;
        bool? excludeDraft = ExcludeFromTracking.IsChecked;
        string status = CategoryStatus.Text;
        categoryView.Refresh();
        if (selection is not null)
        {
            CategoryApplicationRow? selectedApp = categoryApplications.FirstOrDefault(row =>
                StringComparer.OrdinalIgnoreCase.Equals(row.Application, selection.Application));
            if (selectedApp is not null && categoryView.Contains(selectedApp))
            {
                CategoryApplications.SelectedItem = selectedApp;
                CategoryName.Text = draft;
                ProductivityLabel.Text = labelDraft;
                ExcludeFromTracking.IsChecked = excludeDraft;
                CategoryStatus.Text = status;
            }
        }

        RenderCategoryResultStatus();
    }

    private void RenderCategoryResultStatus()
    {
        CategoryResults.Text = categoryApplications.Count == 0 ? "No tracked applications yet."
            : categoryView.IsEmpty ? "No applications match your search and filter." : "";
    }

    private void CategoryApplicationChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = CategoryApplications.SelectedItem as CategoryApplicationRow;
        CategoryName.IsEnabled = selected is not null;
        ProductivityLabel.IsEnabled = selected is not null;
        ExcludeFromTracking.IsEnabled = selected is not null;
        SaveClassificationButton.IsEnabled = selected is not null;
        CategoryName.Text = selected?.Category ?? "";
        ProductivityLabel.Text = selected?.ProductivityLabel ?? "";
        ExcludeFromTracking.IsChecked = selected?.Classification.IsExcluded ?? false;
        CategoryStatus.Text = "";
    }

    private void SaveClassification(object sender, RoutedEventArgs e)
    {
        if (CategoryApplications.SelectedItem is not CategoryApplicationRow selected)
        {
            return;
        }

        try
        {
            string processName = selected.Application;
            ApplicationClassification classification =
                sessionStore.SetApplicationClassification(processName, CategoryName.Text, ProductivityLabel.Text,
                    ExcludeFromTracking.IsChecked == true);
            if (classification == default)
            {
                applicationClassifications.Remove(processName);
            }
            else
            {
                applicationClassifications[processName] = classification;
            }

            if (classification.IsExcluded && !selected.Classification.IsExcluded)
            {
                if (sessionTracker.ExcludeApplication(processName, InputIdleReader.ReadIdleDuration()) is ActivitySnapshot snapshot)
                {
                    openSessions = snapshot.Open;
                    AddToHistory(snapshot.Completed);
                }
                if (StringComparer.OrdinalIgnoreCase.Equals(processName, foregroundProcessName))
                {
                    foregroundProcessName = null;
                }
            }

            CategoryName.Text = classification.Category ?? "";
            ProductivityLabel.Text = classification.ProductivityLabel ?? "";
            categoryApplications[categoryApplications.IndexOf(selected)] =
                selected with { Classification = classification };
            RefreshCategoryFilters();
            RefreshCategoryResults();
            CategoryStatus.Text = "Changes saved.";
        }
        catch (SqliteException)
        {
            CategoryStatus.Text = "Could not save the changes.";
        }
    }

    private void RenderLiveActivity()
    {
        ForegroundProcessName.Text = trackingPaused ? "—"
            : foregroundProcessName ?? "No foreground application detected";
        MediaStatus.Text = mediaAvailable == false ? "Windows media session information is unavailable." : "";
        EstimatedTotal.Text = $"Total estimated use   {FormatDuration(previousEstimated + sessionTracker.EstimatedDuration)}";
        IdleTotal.Text = $"Idle time (after 2 minutes)   {FormatDuration(previousIdle + sessionTracker.IdleDuration)}";

        OpenSessions.ItemsSource = openSessions
            .OrderBy(session => session.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(ToRow)
            .ToArray();
    }

    private void RenderRecentSessions()
    {
        RecentSessions.ItemsSource = recentSessions.Reverse().Select(FormatHistory).ToArray();
    }

    private void RenderTrackingStatus()
    {
        WindowsPauseReason reasons = windowsMonitor?.PauseReasons ?? WindowsPauseReason.None;
        TrackingStatus.Text = reasons switch
        {
            _ when (reasons & WindowsPauseReason.Suspended) != 0 => "Tracking paused while Windows is asleep.",
            _ when (reasons & WindowsPauseReason.Locked) != 0 => "Tracking paused while Windows is locked.",
            _ when manuallyPaused => "Tracking paused. Resume it from the LOCK.IN tray menu.",
            _ when windowsMonitor?.HasSessionNotifications != true => "Windows lock notifications are unavailable.",
            _ => ""
        };
    }

    private void RenderSavingStatus()
    {
        SavingStatus.Text = checkpointNeedsRetry ? "Unable to save activity. LOCK.IN will retry." : "";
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
    private sealed record UsageSummary(string DateLabel, string TotalLabel, IReadOnlyList<UsageRow> Applications,
        IReadOnlyList<CategoryUsageRow> Categories, string Status, string Comparison = "", string PeakHour = "", string SwitchSummary = "",
        string AverageSession = "");
    private sealed record UsageRow(string Application, string? Category, string? ProductivityLabel, string Open, string Estimated,
        string AverageSession);
    private sealed record CategoryUsageRow(string? Category, string Estimated);
    private sealed record CategoryApplicationRow(string Application, ApplicationClassification Classification)
    {
        public string? Category => Classification.Category;
        public string? ProductivityLabel => Classification.ProductivityLabel;
        public string Tracking => Classification.IsExcluded ? "Excluded" : "Included";
    }
    private enum CategoryFilterKind { AllOrNamed, Uncategorized, Excluded }
    private sealed record CategoryFilterOption(string Label, string? Category = null, CategoryFilterKind Kind = CategoryFilterKind.AllOrNamed);
}
