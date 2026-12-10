namespace LockIn.Desktop.Tracking;

internal sealed class FocusReminderRules(
    bool onlySelected,
    IEnumerable<string> applications,
    IEnumerable<string> categories)
{
    private readonly HashSet<string> selectedApps = new(applications, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> selectedCategories = new(categories, StringComparer.OrdinalIgnoreCase);
    private string? previousApplication;

    public bool Observe(string? application, string? category)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(application, previousApplication))
        {
            return false;
        }

        previousApplication = application;
        if (application is null)
        {
            return false;
        }

        bool appSelected = selectedApps.Contains(application);
        if (!onlySelected)
        {
            return appSelected;
        }

        return !appSelected && (category is null || !selectedCategories.Contains(category));
    }
}
