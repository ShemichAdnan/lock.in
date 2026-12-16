using System.ComponentModel;
using LockIn.Desktop.Storage;

namespace LockIn.Desktop;

public partial class MainWindow
{
    internal static string FormatUsageComparison(PeriodUsage current, PeriodUsage previous, string previousDates)
    {
        string label = $"Previous period ({previousDates})";
        if (!previous.Applications.Any(app => app.Estimated.HasValue))
        {
            return $"{label} | No recorded estimate";
        }

        string coverage = previous.HasIncompleteEstimates ? " (partial estimate)" : "";
        string previousTotal = $"{label} | {FormatDuration(previous.Estimated)}{coverage}";
        if (!current.Applications.Any(app => app.Estimated.HasValue))
        {
            return previousTotal;
        }

        TimeSpan difference = current.Estimated - previous.Estimated;
        string change = difference == TimeSpan.Zero ? "Same recorded time so far"
            : $"{FormatDuration(difference.Duration())} {(difference > TimeSpan.Zero ? "more" : "less")} so far";
        return $"{previousTotal} | {change}";
    }

    internal static string FormatAverageSession(PeriodUsage usage) => usage.AverageSession is TimeSpan average
        ? $"Average session: {FormatDuration(average)} across {usage.SessionCount:N0} {(usage.SessionCount == 1 ? "session" : "sessions")}"
        : "Average session: No sessions in this period yet";

    private sealed class UsageReport : INotifyPropertyChanged
    {
        private string search = "";
        private CategoryFilterOption? selectedFilter;

        public event PropertyChangedEventHandler? PropertyChanged;
        public UsageSummary Summary { get; private set; } = new("", "", [], [], "");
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
        }

        private void Notify(string propertyName) => PropertyChanged?.Invoke(this, new(propertyName));
    }
}
