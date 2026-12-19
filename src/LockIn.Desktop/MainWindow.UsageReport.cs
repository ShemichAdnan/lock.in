using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LockIn.Desktop.Insights;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private UsageReport? SelectedReport => (DashboardTabs.SelectedItem as TabItem)?.Content as UsageReport;

    private bool ShowsCurrentPeriod => SelectedReport?.PeriodStart is null;

    private void ShowPreviousPeriod(object sender, RoutedEventArgs e) => MovePeriod(sender, -1);

    private void ShowNextPeriod(object sender, RoutedEventArgs e) => MovePeriod(sender, 1);

    private void ShowCurrentPeriod(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is UsageReport report)
        {
            report.PeriodStart = null;
            RenderUsage();
        }
    }

    private void MovePeriod(object sender, int steps)
    {
        if (((FrameworkElement)sender).DataContext is not UsageReport report)
        {
            return;
        }

        DateOnly current = PeriodBounds(report.Period, DateOnly.FromDateTime(DateTime.Today)).FirstDay;
        DateOnly moved = ShiftPeriod(report.Period, report.PeriodStart ?? current, steps);
        report.PeriodStart = moved < current ? moved : null;
        RenderUsage();
    }

    private void RenderUsage()
    {
        if (SelectedReport is not UsageReport report)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        displayedUsageDate = today;
        DateOnly currentStart = PeriodBounds(report.Period, today).FirstDay;
        if (report.PeriodStart >= currentStart)
        {
            report.PeriodStart = null;
        }

        var (firstDay, endExclusive) = PeriodBounds(report.Period, report.PeriodStart ?? currentStart);
        if (report.DisplayedStart != firstDay)
        {
            report.DisplayedStart = firstDay;
            report.ExportStatus = "";
        }
        bool inProgress = report.PeriodStart is null;
        string noun = PeriodNoun(report.Period);
        string currentLabel = report.Period switch
        {
            ReportPeriod.Week => "This week",
            ReportPeriod.Month => "This month",
            _ => "Today"
        };
        string dateLabel = PeriodLabel(report.Period, firstDay, endExclusive);

        try
        {
            TimeZoneInfo zone = TimeZoneInfo.Local;
            PeriodUsage usage = sessionStore.ReadUsage(firstDay, endExclusive, zone);
            PeriodUsage previous = sessionStore.ReadUsage(ShiftPeriod(report.Period, firstDay, -1), firstDay, zone);
            int days = endExclusive.DayNumber - firstDay.DayNumber;
            TimeSpan?[] daily = report.Period == ReportPeriod.Day ? [] : Enumerable.Range(0, days)
                .Select(index => firstDay.AddDays(index))
                .Select(day => day > today ? null : sessionStore.ReadUsage(day, day.AddDays(1), zone))
                .Select(day => day is not null && day.Applications.Any(app => app.Estimated.HasValue) ? day.Estimated : (TimeSpan?)null)
                .ToArray();
            var (focusTotal, focusCompleted) = sessionStore.ReadFocusTotals(firstDay, endExclusive, zone);
            long? switches = sessionStore.ReadFocusSwitches(firstDay, endExclusive);
            Func<string, string?> categoryOf = name => applicationClassifications.GetValueOrDefault(name).Category;
            IReadOnlyList<SummaryLine> lines = BuildPeriodSummary(new(report.Period, firstDay, inProgress, usage, previous, daily,
                sessionStore.ReadPeakHour(firstDay, endExclusive), switches, focusTotal, focusCompleted), categoryOf);
            IReadOnlyList<string> insights = UsageInsights.Build(new(noun, inProgress, usage, previous, categoryOf,
                sessionStore.ReadTimeline(firstDay, endExclusive, zone), switches,
                sessionStore.ReadHourlyTotals(firstDay, endExclusive), focusTotal, focusCompleted, zone));

            string total = $"Total estimated use{(inProgress ? " so far" : "")}   {FormatDuration(usage.Estimated)}";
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
                ? $"No activity saved for this {noun}{(inProgress ? " yet" : "")}."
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
            report.Update(new UsageSummary(dateLabel, total, rows, categories, status, lines, currentLabel, !inProgress, insights),
                BuildCategoryFilters());
        }
        catch (SqliteException)
        {
            report.Update(new UsageSummary(dateLabel, "", [], [], "Could not load activity for this period.", [],
                currentLabel, !inProgress, []), BuildCategoryFilters());
        }
    }

    private sealed class UsageReport(ReportPeriod period) : INotifyPropertyChanged
    {
        private string search = "";
        private string exportStatus = "";
        private CategoryFilterOption? selectedFilter;

        public event PropertyChangedEventHandler? PropertyChanged;
        public ReportPeriod Period { get; } = period;
        public DateOnly? PeriodStart { get; set; }
        public DateOnly DisplayedStart { get; set; }
        public bool CanExport => VisibleApplications.Count > 0;

        public string ExportStatus
        {
            get => exportStatus;
            set
            {
                exportStatus = value;
                Notify(nameof(ExportStatus));
            }
        }
        public UsageSummary Summary { get; private set; } = new("", "", [], [], "", [], "", false, []);
        public IReadOnlyList<CategoryFilterOption> Filters { get; private set; } = [];
        public IReadOnlyList<UsageRow> VisibleApplications { get; private set; } = [];
        public string FilterStatus => Summary.Applications.Count > 0 && VisibleApplications.Count == 0
            ? "No applications match your search and filter."
            : "";

        public string Search
        {
            get => search;
            set
            {
                search = value;
                RefreshVisibleApplications();
            }
        }

        public CategoryFilterOption? SelectedFilter
        {
            get => selectedFilter;
            set
            {
                selectedFilter = value;
                RefreshVisibleApplications();
            }
        }

        public void Update(UsageSummary summary, IReadOnlyList<CategoryFilterOption> filters)
        {
            Summary = summary;
            Notify(nameof(Summary));

            if (!Filters.SequenceEqual(filters))
            {
                CategoryFilterOption retained = FindCategoryFilter(filters, selectedFilter);
                Filters = filters;
                Notify(nameof(Filters));
                selectedFilter = retained;
                Notify(nameof(SelectedFilter));
            }

            RefreshVisibleApplications();
        }

        private void RefreshVisibleApplications()
        {
            VisibleApplications = Summary.Applications
                .Where(row => MatchesApplication(row.Application, search, row.Category, selectedFilter))
                .ToArray();
            Notify(nameof(VisibleApplications));
            Notify(nameof(FilterStatus));
            Notify(nameof(CanExport));
        }

        private void Notify(string propertyName) => PropertyChanged?.Invoke(this, new(propertyName));
    }
}
