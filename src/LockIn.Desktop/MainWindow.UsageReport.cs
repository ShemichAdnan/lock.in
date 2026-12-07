using System.ComponentModel;

namespace LockIn.Desktop;

public partial class MainWindow
{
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
