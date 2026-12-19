using LockIn.Desktop.Insights;
using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;

namespace LockIn.Tests;

public sealed class UsageInsightsTests
{
    private static readonly DateTimeOffset Morning = new(2026, 1, 7, 9, 0, 0, TimeSpan.Zero);
    private static readonly PeriodUsage Empty = new([], TimeSpan.Zero, false);

    [Fact]
    public void ShortBreaksDoNotEndALongStretch()
    {
        ActivitySegment[] segments =
        [
            Segment("editor", Morning, 70),
            Segment("browser", Morning.AddMinutes(73), 60),
            Segment("editor", Morning.AddMinutes(150), 20)
        ];

        IReadOnlyList<string> insights = UsageInsights.Build(Data(segments: segments));

        Assert.Equal(["You went 2h 13m without a 5-minute break, starting at 09:00. Short breaks help keep focus."], insights);
    }

    [Fact]
    public void CountsSeveralLongStretchesAndNamesTheDayForLongerPeriods()
    {
        ActivitySegment[] segments =
        [
            Segment("editor", Morning, 125),
            Segment("game", Morning.AddHours(8), 190)
        ];

        IReadOnlyList<string> insights = UsageInsights.Build(Data(segments: segments, noun: "week"));

        Assert.Equal(["You had 2 stretches of 2h or more without a 5-minute break. The longest was 3h 10m, starting Wed at 17:00."], insights);
    }

    [Fact]
    public void LateNightUseNeedsHalfAnHourBeforeFive()
    {
        var hours = new TimeSpan[24];
        hours[1] = TimeSpan.FromMinutes(20);
        hours[4] = TimeSpan.FromMinutes(15);
        hours[5] = TimeSpan.FromHours(3);

        Assert.Equal(["You used the computer for 35m between midnight and 5:00. Late screen time can make it harder to sleep."],
            UsageInsights.Build(Data(hourly: hours)));
        hours[4] = TimeSpan.FromMinutes(5);
        Assert.Empty(UsageInsights.Build(Data(hourly: hours)));
    }

    [Fact]
    public void FrequentSwitchingNamesTheBusiestHour()
    {
        var usage = Usage(("editor", 60), ("browser", 60));
        ActivitySegment[] segments =
        [
            Segment("editor", Morning.AddHours(5), 2),
            Segment("browser", Morning.AddHours(5).AddMinutes(2), 2),
            Segment("editor", Morning.AddHours(5).AddMinutes(4), 2),
            Segment("browser", Morning.AddMinutes(30), 2)
        ];

        IReadOnlyList<string> insights = UsageInsights.Build(Data(usage: usage, segments: segments, switches: 60));

        Assert.Equal(["You switched apps about every 2 minutes of use (60 switches). Most switching happened between 14:00 and 15:00. " +
            "Grouping similar tasks can reduce switching."], insights);
        Assert.Empty(UsageInsights.Build(Data(usage: usage, switches: 30)));
    }

    [Fact]
    public void ReportsTheLargestCategoryRiseAndFallForFinishedPeriods()
    {
        var current = Usage(("game", 180), ("editor", 60), ("chat", 40));
        var previous = Usage(("game", 60), ("editor", 150), ("chat", 30));
        Func<string, string?> categories = name => name switch { "game" => "Gaming", "editor" => "Development", _ => null };

        IReadOnlyList<string> finished = UsageInsights.Build(Data(usage: current, previous: previous, categoryOf: categories, noun: "week"));
        Assert.Equal(
        [
            "Gaming rose by 2h (200%) compared with the previous week.",
            "Development fell by 1h 30m (60%) compared with the previous week."
        ], finished);

        IReadOnlyList<string> soFar = UsageInsights.Build(Data(usage: current, previous: previous, categoryOf: categories,
            noun: "week", inProgress: true));
        Assert.Equal(["Gaming: 3h so far, already 2h more than all of the previous week."], soFar);
    }

    [Fact]
    public void NewCategoryNeedsNoPercentage()
    {
        IReadOnlyList<string> insights = UsageInsights.Build(Data(usage: Usage(("game", 45), ("editor", 10)),
            previous: Usage(("editor", 10)), categoryOf: name => name == "game" ? "Gaming" : "Development"));

        Assert.Equal(["Gaming: 45m, with no recorded time in the previous day."], insights);
    }

    [Theory]
    [InlineData(4, 4, "You completed all 4 focus sessions.")]
    [InlineData(5, 2, "Only 2 of 5 focus sessions were completed. Shorter sessions may be easier to finish.")]
    [InlineData(4, 2, null)]
    [InlineData(2, 2, null)]
    public void FocusResultsNeedAFewSessions(int total, int completed, string? expected)
    {
        IReadOnlyList<string> insights = UsageInsights.Build(Data(focusTotal: total, focusCompleted: completed));

        Assert.Equal(expected is null ? [] : [expected], insights);
    }

    [Theory]
    [InlineData(45, "45m")]
    [InlineData(60, "1h")]
    [InlineData(125, "2h 05m")]
    public void FormatsSpansForSentences(int minutes, string expected)
    {
        Assert.Equal(expected, UsageInsights.FormatSpan(TimeSpan.FromMinutes(minutes)));
    }

    private static InsightData Data(PeriodUsage? usage = null, PeriodUsage? previous = null, Func<string, string?>? categoryOf = null,
        ActivitySegment[]? segments = null, long? switches = null, TimeSpan[]? hourly = null, int focusTotal = 0,
        int focusCompleted = 0, string noun = "day", bool inProgress = false) =>
        new(noun, inProgress, usage ?? Empty, previous ?? Empty, categoryOf ?? (_ => null), segments ?? [], switches, hourly,
            focusTotal, focusCompleted, TimeZoneInfo.Utc);

    private static PeriodUsage Usage(params (string Name, int Minutes)[] apps)
    {
        ApplicationUsage[] rows = apps.Select(app => new ApplicationUsage(app.Name, TimeSpan.FromMinutes(app.Minutes),
            TimeSpan.FromMinutes(app.Minutes))).ToArray();
        return new(rows, TimeSpan.FromMinutes(apps.Sum(app => app.Minutes)), false);
    }

    private static ActivitySegment Segment(string name, DateTimeOffset start, int minutes) =>
        new(Guid.NewGuid(), name, start, start.AddMinutes(minutes));
}
