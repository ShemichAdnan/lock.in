using System.Globalization;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;

namespace LockIn.Desktop.Insights;

internal static class UsageInsights
{
    public const int MaximumInsights = 5;
    public static readonly TimeSpan BreakLength = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan LongStretch = TimeSpan.FromHours(2);
    public static readonly TimeSpan MinimumUseForSwitching = TimeSpan.FromHours(1);
    public const double FrequentSwitchMinutes = 3;
    public static readonly TimeSpan LateNightThreshold = TimeSpan.FromMinutes(30);
    public const int LateNightEndHour = 5;
    public static readonly TimeSpan MinimumCategoryChange = TimeSpan.FromMinutes(30);
    public const double MinimumCategoryChangeRatio = 0.25;
    public const int MinimumFocusSessions = 3;

    public static IReadOnlyList<string> Build(InsightData data)
    {
        var insights = new List<string>();
        AddLongStretches(data, insights);
        AddLateNightUse(data, insights);
        AddFrequentSwitching(data, insights);
        AddCategoryChanges(data, insights);
        AddFocusResults(data, insights);
        return insights.Take(MaximumInsights).ToArray();
    }

    private static void AddLongStretches(InsightData data, List<string> insights)
    {
        var stretches = Stretches(data.Segments).Where(stretch => stretch.End - stretch.Start >= LongStretch).ToArray();
        if (stretches.Length == 0)
        {
            return;
        }

        var longest = stretches.OrderByDescending(stretch => stretch.End - stretch.Start).ThenBy(stretch => stretch.Start).First();
        string start = FormatMoment(longest.Start, data);
        insights.Add(stretches.Length == 1
            ? $"You went {FormatSpan(longest.End - longest.Start)} without a 5-minute break, starting {start}. Short breaks help keep focus."
            : $"You had {stretches.Length} stretches of 2h or more without a 5-minute break. " +
              $"The longest was {FormatSpan(longest.End - longest.Start)}, starting {start}.");
    }

    private static IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> Stretches(IEnumerable<ActivitySegment> segments)
    {
        (DateTimeOffset Start, DateTimeOffset End)? current = null;
        foreach (ActivitySegment segment in segments.OrderBy(segment => segment.StartedAt))
        {
            if (current is { } open && segment.StartedAt - open.End < BreakLength)
            {
                current = (open.Start, segment.EndedAt > open.End ? segment.EndedAt : open.End);
                continue;
            }

            if (current is { } finished)
            {
                yield return finished;
            }
            current = (segment.StartedAt, segment.EndedAt);
        }

        if (current is { } last)
        {
            yield return last;
        }
    }

    private static void AddLateNightUse(InsightData data, List<string> insights)
    {
        if (data.HourlyTotals is not { } hours)
        {
            return;
        }

        TimeSpan lateNight = TimeSpan.FromTicks(hours.Take(LateNightEndHour).Sum(hour => hour.Ticks));
        if (lateNight >= LateNightThreshold)
        {
            insights.Add($"You used the computer for {FormatSpan(lateNight)} between midnight and 5:00. Late screen time can make it harder to sleep.");
        }
    }

    private static void AddFrequentSwitching(InsightData data, List<string> insights)
    {
        if (data.Switches is not long switches || switches == 0 || data.Usage.Estimated < MinimumUseForSwitching)
        {
            return;
        }

        double minutesPerSwitch = data.Usage.Estimated.TotalMinutes / switches;
        if (minutesPerSwitch >= FrequentSwitchMinutes)
        {
            return;
        }

        string every = minutesPerSwitch < 1.5 ? "about every minute" : $"about every {Math.Round(minutesPerSwitch):0} minutes";
        string busiest = BusiestSwitchingHour(data) is int hour
            ? $" Most switching happened between {hour:00}:00 and {(hour + 1) % 24:00}:00."
            : "";
        insights.Add($"You switched apps {every} of use ({switches:N0} switches).{busiest} Grouping similar tasks can reduce switching.");
    }

    private static int? BusiestSwitchingHour(InsightData data)
    {
        var counts = new int[24];
        ActivitySegment? previous = null;
        foreach (ActivitySegment segment in data.Segments.OrderBy(segment => segment.StartedAt))
        {
            if (previous is not null && segment.StartedAt - previous.EndedAt < BreakLength &&
                !StringComparer.OrdinalIgnoreCase.Equals(previous.ProcessName, segment.ProcessName))
            {
                counts[TimeZoneInfo.ConvertTime(segment.StartedAt, data.Zone).Hour]++;
            }
            previous = segment;
        }

        int max = counts.Max();
        return max > 0 ? Array.IndexOf(counts, max) : null;
    }

    private static void AddCategoryChanges(InsightData data, List<string> insights)
    {
        if (!data.Usage.Applications.Any(app => app.Estimated.HasValue) ||
            !data.Previous.Applications.Any(app => app.Estimated.HasValue))
        {
            return;
        }

        Dictionary<string, TimeSpan> current = ByCategory(data.Usage, data.CategoryOf);
        Dictionary<string, TimeSpan> previous = ByCategory(data.Previous, data.CategoryOf);
        var changes = current.Keys.Union(previous.Keys, StringComparer.OrdinalIgnoreCase)
            .Select(category => (Category: category, Current: current.GetValueOrDefault(category),
                Previous: previous.GetValueOrDefault(category)))
            .Select(change => (change.Category, change.Current, change.Previous, Difference: change.Current - change.Previous))
            .ToArray();
        string previousPeriod = $"the previous {data.PeriodNoun}";

        var increase = changes
            .Where(change => change.Difference >= MinimumCategoryChange &&
                (change.Previous == TimeSpan.Zero || change.Difference.Ticks >= change.Previous.Ticks * MinimumCategoryChangeRatio))
            .OrderByDescending(change => change.Difference)
            .ThenBy(change => change.Category, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (increase.Category is not null)
        {
            insights.Add(increase.Previous == TimeSpan.Zero
                ? $"{increase.Category}: {FormatSpan(increase.Current)}{(data.InProgress ? " so far" : "")}, with no recorded time in {previousPeriod}."
                : data.InProgress
                    ? $"{increase.Category}: {FormatSpan(increase.Current)} so far, already {FormatSpan(increase.Difference)} more than all of {previousPeriod}."
                    : $"{increase.Category} rose by {FormatSpan(increase.Difference)} ({Percent(increase.Difference, increase.Previous)}) compared with {previousPeriod}.");
        }

        if (data.InProgress)
        {
            return;
        }

        var decrease = changes
            .Where(change => -change.Difference >= MinimumCategoryChange &&
                (-change.Difference).Ticks >= change.Previous.Ticks * MinimumCategoryChangeRatio)
            .OrderBy(change => change.Difference)
            .ThenBy(change => change.Category, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (decrease.Category is not null)
        {
            insights.Add($"{decrease.Category} fell by {FormatSpan(-decrease.Difference)} ({Percent(-decrease.Difference, decrease.Previous)}) compared with {previousPeriod}.");
        }
    }

    private static Dictionary<string, TimeSpan> ByCategory(PeriodUsage usage, Func<string, string?> categoryOf) => usage.Applications
        .Where(app => app.Estimated > TimeSpan.Zero)
        .GroupBy(app => categoryOf(app.Name) ?? "Uncategorized", StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => TimeSpan.FromTicks(group.Sum(app => app.Estimated!.Value.Ticks)),
            StringComparer.OrdinalIgnoreCase);

    private static void AddFocusResults(InsightData data, List<string> insights)
    {
        if (data.FocusTotal < MinimumFocusSessions)
        {
            return;
        }

        if (data.FocusCompleted == data.FocusTotal)
        {
            insights.Add($"You completed all {data.FocusTotal:N0} focus sessions.");
        }
        else if (data.FocusCompleted * 2 < data.FocusTotal)
        {
            insights.Add($"Only {data.FocusCompleted:N0} of {data.FocusTotal:N0} focus sessions were completed. Shorter sessions may be easier to finish.");
        }
    }

    private static string FormatMoment(DateTimeOffset moment, InsightData data)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(moment, data.Zone);
        return local.ToString(data.PeriodNoun == "day" ? "'at' HH:mm" : "ddd 'at' HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Percent(TimeSpan change, TimeSpan baseline) =>
        $"{Math.Round(change.TotalMinutes / baseline.TotalMinutes * 100):0}%";

    internal static string FormatSpan(TimeSpan span)
    {
        long minutes = (long)Math.Round(span.TotalMinutes);
        return minutes switch
        {
            < 60 => $"{minutes}m",
            _ when minutes % 60 == 0 => $"{minutes / 60}h",
            _ => $"{minutes / 60}h {minutes % 60:00}m"
        };
    }
}

internal sealed record InsightData(string PeriodNoun, bool InProgress, PeriodUsage Usage, PeriodUsage Previous,
    Func<string, string?> CategoryOf, IReadOnlyList<ActivitySegment> Segments, long? Switches, TimeSpan[]? HourlyTotals,
    long FocusTotal, long FocusCompleted, TimeZoneInfo Zone);
