using System.Globalization;
using System.Windows;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private const int TopApplicationsInSummary = 3;
    private DateOnly? weeklySummaryStart;

    internal static WeeklySummaryView BuildWeeklySummary(WeeklySummaryData data, Func<string, string?> categoryOf)
    {
        DateOnly lastDay = data.FirstDay.AddDays(6);
        string title = $"Week of {data.FirstDay:d} – {lastDay:d}{(data.InProgress ? " (so far)" : "")}";
        if (!data.Week.Applications.Any(app => app.Estimated.HasValue))
        {
            return new(title, [], "No recorded estimate for this week.");
        }

        var lines = new List<WeeklySummaryLine> { new("Total estimated use", FormatDuration(data.Week.Estimated)) };
        if (data.PreviousWeek.Applications.Any(app => app.Estimated.HasValue))
        {
            TimeSpan difference = data.Week.Estimated - data.PreviousWeek.Estimated;
            lines.Add(new("Compared with the week before", difference == TimeSpan.Zero
                ? "Same recorded time"
                : $"{FormatDuration(difference.Duration())} {(difference > TimeSpan.Zero ? "more" : "less")}"));
        }
        else
        {
            lines.Add(new("Compared with the week before", "No recorded estimate for the week before"));
        }

        var activeDays = data.DailyEstimates
            .Select((estimate, index) => (Day: data.FirstDay.AddDays(index), Estimate: estimate.GetValueOrDefault()))
            .Where(day => day.Estimate > TimeSpan.Zero)
            .ToArray();
        lines.Add(new("Active days", $"{activeDays.Length} of 7"));
        if (activeDays.Length > 0)
        {
            lines.Add(new("Daily average on active days",
                FormatDuration(TimeSpan.FromTicks(activeDays.Sum(day => day.Estimate.Ticks) / activeDays.Length))));
            var busiest = activeDays.OrderByDescending(day => day.Estimate).ThenBy(day => day.Day).First();
            lines.Add(new("Busiest day",
                $"{busiest.Day.ToString("dddd", CultureInfo.InvariantCulture)} · {FormatDuration(busiest.Estimate)}"));
        }

        var topApplications = data.Week.Applications
            .Where(app => app.Estimated > TimeSpan.Zero)
            .Take(TopApplicationsInSummary)
            .Select(app => $"{app.Name} {FormatDuration(app.Estimated!.Value)}")
            .ToArray();
        if (topApplications.Length > 0)
        {
            lines.Add(new("Top applications", string.Join(", ", topApplications)));
        }

        var topCategory = data.Week.Applications
            .Where(app => app.Estimated > TimeSpan.Zero)
            .GroupBy(app => categoryOf(app.Name) ?? "Uncategorized", StringComparer.OrdinalIgnoreCase)
            .Select(group => (Category: group.Key, Estimated: TimeSpan.FromTicks(group.Sum(app => app.Estimated!.Value.Ticks))))
            .OrderByDescending(group => group.Estimated)
            .ThenBy(group => group.Category, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (topCategory.Category is not null)
        {
            lines.Add(new("Top category", $"{topCategory.Category} · {FormatDuration(topCategory.Estimated)}"));
        }

        lines.Add(new("Most active hour", data.PeakHour is { } peak
            ? $"{peak.Hour:00}:00–{(peak.Hour + 1) % 24:00}:00 · {FormatDuration(peak.Estimated)}"
            : "No hourly data yet"));
        lines.Add(new("App switches", data.Switches is long switches ? $"{switches:N0}" : "No recorded data yet"));
        lines.Add(new("Focus sessions", data.FocusTotal == 0
            ? "None"
            : $"{data.FocusCompleted:N0} of {data.FocusTotal:N0} completed"));

        string note = data.Week.HasIncompleteEstimates
            ? "Some saved sessions have no estimate for this week and are excluded from the totals."
            : "";
        return new(title, lines, note);
    }

    private void ShowPreviousWeekSummary(object sender, RoutedEventArgs e) => MoveWeeklySummary(-7);

    private void ShowNextWeekSummary(object sender, RoutedEventArgs e) => MoveWeeklySummary(7);

    private void MoveWeeklySummary(int days)
    {
        weeklySummaryStart = (weeklySummaryStart ?? DefaultWeeklySummaryStart()).AddDays(days);
        RefreshWeeklySummary();
    }

    private static DateOnly DefaultWeeklySummaryStart() =>
        LocalDay.StartOfWeek(DateOnly.FromDateTime(DateTime.Today)).AddDays(-7);

    private void RefreshWeeklySummary()
    {
        DateOnly currentWeek = LocalDay.StartOfWeek(DateOnly.FromDateTime(DateTime.Today));
        DateOnly firstDay = weeklySummaryStart ?? DefaultWeeklySummaryStart();
        if (firstDay > currentWeek)
        {
            firstDay = currentWeek;
        }
        weeklySummaryStart = firstDay;
        DateOnly endExclusive = firstDay.AddDays(7);
        NextWeekSummaryButton.IsEnabled = firstDay < currentWeek;

        try
        {
            TimeZoneInfo zone = TimeZoneInfo.Local;
            PeriodUsage week = sessionStore.ReadUsage(firstDay, endExclusive, zone);
            TimeSpan?[] daily = Enumerable.Range(0, 7)
                .Select(index => sessionStore.ReadUsage(firstDay.AddDays(index), firstDay.AddDays(index + 1), zone))
                .Select(day => day.Applications.Any(app => app.Estimated.HasValue) ? day.Estimated : (TimeSpan?)null)
                .ToArray();
            var (focusTotal, focusCompleted) = sessionStore.ReadFocusTotals(firstDay, endExclusive, zone);
            var data = new WeeklySummaryData(firstDay, firstDay == currentWeek, week,
                sessionStore.ReadUsage(firstDay.AddDays(-7), firstDay, zone), daily,
                sessionStore.ReadPeakHour(firstDay, endExclusive), sessionStore.ReadFocusSwitches(firstDay, endExclusive),
                focusTotal, focusCompleted);
            WeeklySummaryView view = BuildWeeklySummary(data, name => applicationClassifications.GetValueOrDefault(name).Category);
            WeeklySummaryTitle.Text = view.Title;
            WeeklySummaryLines.ItemsSource = view.Lines;
            WeeklySummaryStatus.Text = view.Note;
        }
        catch (SqliteException)
        {
            WeeklySummaryLines.ItemsSource = null;
            WeeklySummaryStatus.Text = "Could not load the summary for this week.";
        }
    }

    internal sealed record WeeklySummaryData(DateOnly FirstDay, bool InProgress, PeriodUsage Week, PeriodUsage PreviousWeek,
        IReadOnlyList<TimeSpan?> DailyEstimates, (int Hour, TimeSpan Estimated)? PeakHour, long? Switches,
        long FocusTotal, long FocusCompleted);
    internal sealed record WeeklySummaryView(string Title, IReadOnlyList<WeeklySummaryLine> Lines, string Note);
    internal sealed record WeeklySummaryLine(string Label, string Value);
}
