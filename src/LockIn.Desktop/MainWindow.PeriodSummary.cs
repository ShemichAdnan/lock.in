using System.Globalization;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;

namespace LockIn.Desktop;

internal enum ReportPeriod { Day, Week, Month }

public partial class MainWindow
{
    private const int TopApplicationsInSummary = 3;

    internal static (DateOnly FirstDay, DateOnly EndExclusive) PeriodBounds(ReportPeriod period, DateOnly day)
    {
        DateOnly first = period switch
        {
            ReportPeriod.Week => LocalDay.StartOfWeek(day),
            ReportPeriod.Month => LocalDay.StartOfMonth(day),
            _ => day
        };
        return (first, ShiftPeriod(period, first, 1));
    }

    internal static DateOnly ShiftPeriod(ReportPeriod period, DateOnly firstDay, int steps) => period switch
    {
        ReportPeriod.Week => firstDay.AddDays(7 * steps),
        ReportPeriod.Month => firstDay.AddMonths(steps),
        _ => firstDay.AddDays(steps)
    };

    private static string PeriodNoun(ReportPeriod period) => period switch
    {
        ReportPeriod.Week => "week",
        ReportPeriod.Month => "month",
        _ => "day"
    };

    private static string PeriodLabel(ReportPeriod period, DateOnly firstDay, DateOnly endExclusive) => period switch
    {
        ReportPeriod.Week => $"{firstDay:d} – {endExclusive.AddDays(-1):d}",
        ReportPeriod.Month => firstDay.ToString("Y"),
        _ => firstDay.ToString("D")
    };

    internal static string FormatUsageComparison(PeriodUsage current, PeriodUsage previous, bool inProgress)
    {
        if (!previous.Applications.Any(app => app.Estimated.HasValue))
        {
            return "No recorded estimate";
        }

        string previousTotal = $"{FormatDuration(previous.Estimated)}{(previous.HasIncompleteEstimates ? " (partial estimate)" : "")}";
        if (!current.Applications.Any(app => app.Estimated.HasValue))
        {
            return previousTotal;
        }

        TimeSpan difference = current.Estimated - previous.Estimated;
        string soFar = inProgress ? " so far" : "";
        string change = difference == TimeSpan.Zero ? $"Same recorded time{soFar}"
            : $"{FormatDuration(difference.Duration())} {(difference > TimeSpan.Zero ? "more" : "less")}{soFar}";
        return $"{previousTotal} · {change}";
    }

    internal static string FormatAverageSession(PeriodUsage usage) => usage.AverageSession is TimeSpan average
        ? $"{FormatDuration(average)} across {usage.SessionCount:N0} {(usage.SessionCount == 1 ? "session" : "sessions")}"
        : "No sessions in this period yet";

    internal static IReadOnlyList<SummaryLine> BuildPeriodSummary(PeriodSummaryData data, Func<string, string?> categoryOf)
    {
        if (!data.Usage.Applications.Any(app => app.Estimated.HasValue))
        {
            return [];
        }

        string noun = PeriodNoun(data.Period);
        var lines = new List<SummaryLine>
        {
            new($"Previous {noun}", FormatUsageComparison(data.Usage, data.Previous, data.InProgress))
        };

        if (data.Period != ReportPeriod.Day)
        {
            var activeDays = data.DailyEstimates
                .Select((estimate, index) => (Day: data.FirstDay.AddDays(index), Estimate: estimate.GetValueOrDefault()))
                .Where(day => day.Estimate > TimeSpan.Zero)
                .ToArray();
            lines.Add(new("Active days", $"{activeDays.Length} of {data.DailyEstimates.Count}"));
            if (activeDays.Length > 0)
            {
                lines.Add(new("Daily average on active days",
                    FormatDuration(TimeSpan.FromTicks(activeDays.Sum(day => day.Estimate.Ticks) / activeDays.Length))));
                var busiest = activeDays.OrderByDescending(day => day.Estimate).ThenBy(day => day.Day).First();
                string dayName = busiest.Day.ToString(data.Period == ReportPeriod.Week ? "dddd" : "dddd d", CultureInfo.InvariantCulture);
                lines.Add(new("Busiest day", $"{dayName} · {FormatDuration(busiest.Estimate)}"));
            }
        }

        lines.Add(new("Average session", FormatAverageSession(data.Usage)));

        var topApplications = data.Usage.Applications
            .Where(app => app.Estimated > TimeSpan.Zero)
            .Take(TopApplicationsInSummary)
            .Select(app => $"{app.Name} {FormatDuration(app.Estimated!.Value)}")
            .ToArray();
        if (topApplications.Length > 0)
        {
            lines.Add(new("Top applications", string.Join(", ", topApplications)));
        }

        var topCategory = data.Usage.Applications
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
        return lines;
    }

    internal sealed record PeriodSummaryData(ReportPeriod Period, DateOnly FirstDay, bool InProgress, PeriodUsage Usage,
        PeriodUsage Previous, IReadOnlyList<TimeSpan?> DailyEstimates, (int Hour, TimeSpan Estimated)? PeakHour, long? Switches,
        long FocusTotal, long FocusCompleted);
    internal sealed record SummaryLine(string Label, string Value);
}
