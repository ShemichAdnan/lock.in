using LockIn.Desktop;
using LockIn.Desktop.Storage;

namespace LockIn.Tests;

public sealed class PeriodSummaryTests
{
    private static readonly DateOnly Monday = new(2026, 1, 5);

    [Fact]
    public void WeeklySummaryUsesRecordedEstimates()
    {
        var week = new PeriodUsage(
        [
            new("editor", TimeSpan.FromHours(4), TimeSpan.FromHours(3)),
            new("game", TimeSpan.FromHours(2), TimeSpan.FromHours(2)),
            new("chat", TimeSpan.FromHours(1), TimeSpan.FromMinutes(30)),
            new("notes", TimeSpan.FromHours(1), TimeSpan.FromMinutes(10))
        ], TimeSpan.FromMinutes(340), HasIncompleteEstimates: false, SessionCount: 4, AverageSession: TimeSpan.FromMinutes(85));
        var previous = new PeriodUsage([new("editor", TimeSpan.FromHours(5), TimeSpan.FromHours(5))], TimeSpan.FromHours(5), false);
        TimeSpan?[] daily = [TimeSpan.FromHours(2), null, TimeSpan.FromMinutes(220), TimeSpan.Zero, null, null, null];
        var data = new MainWindow.PeriodSummaryData(ReportPeriod.Week, Monday, InProgress: false, week, previous, daily,
            (21, TimeSpan.FromMinutes(90)), 140, FocusTotal: 4, FocusCompleted: 3);

        IReadOnlyList<MainWindow.SummaryLine> lines = MainWindow.BuildPeriodSummary(data,
            name => name is "editor" or "notes" ? "Development" : name == "game" ? "Gaming" : null);

        Assert.Equal(
        [
            new MainWindow.SummaryLine("Previous week", "05:00:00 · 00:40:00 more"),
            new MainWindow.SummaryLine("Active days", "2 of 7"),
            new MainWindow.SummaryLine("Daily average on active days", "02:50:00"),
            new MainWindow.SummaryLine("Busiest day", "Wednesday · 03:40:00"),
            new MainWindow.SummaryLine("Average session", "01:25:00 across 4 sessions"),
            new MainWindow.SummaryLine("Top applications", "editor 03:00:00, game 02:00:00, chat 00:30:00"),
            new MainWindow.SummaryLine("Top category", "Development · 03:10:00"),
            new MainWindow.SummaryLine("Most active hour", "21:00–22:00 · 01:30:00"),
            new MainWindow.SummaryLine("App switches", "140"),
            new MainWindow.SummaryLine("Focus sessions", "3 of 4 completed")
        ], lines);
    }

    [Fact]
    public void DailySummarySkipsDayCountsAndMonthlyNamesTheDate()
    {
        var usage = new PeriodUsage([new("editor", TimeSpan.FromHours(1), TimeSpan.FromMinutes(45))], TimeSpan.FromMinutes(45), false);
        var none = new PeriodUsage([], TimeSpan.Zero, false);

        var day = MainWindow.BuildPeriodSummary(new(ReportPeriod.Day, Monday, true, usage, none, [], null, null, 0, 0), _ => null);
        Assert.Equal("Previous day", day[0].Label);
        Assert.DoesNotContain(day, line => line.Label is "Active days" or "Busiest day");

        TimeSpan?[] daily = new TimeSpan?[31];
        daily[13] = TimeSpan.FromMinutes(45);
        var month = MainWindow.BuildPeriodSummary(
            new(ReportPeriod.Month, new DateOnly(2026, 1, 1), false, usage, none, daily, null, null, 0, 0), _ => null);
        Assert.Contains(new MainWindow.SummaryLine("Active days", "1 of 31"), month);
        Assert.Contains(new MainWindow.SummaryLine("Busiest day", "Wednesday 14 · 00:45:00"), month);
    }

    [Fact]
    public void PeriodWithoutEstimatesHasNoSummaryLines()
    {
        var empty = new PeriodUsage([], TimeSpan.Zero, false);
        var data = new MainWindow.PeriodSummaryData(ReportPeriod.Week, Monday, true, empty, empty, new TimeSpan?[7], null, null, 0, 0);

        Assert.Empty(MainWindow.BuildPeriodSummary(data, _ => null));
    }

    [Fact]
    public void MissingDataIsDescribedInsteadOfShownAsZero()
    {
        var week = new PeriodUsage([new("editor", TimeSpan.FromHours(1), TimeSpan.FromMinutes(45))], TimeSpan.FromMinutes(45), true);
        var data = new MainWindow.PeriodSummaryData(ReportPeriod.Week, Monday, false, week, new PeriodUsage([], TimeSpan.Zero, false),
            [TimeSpan.FromMinutes(45), null, null, null, null, null, null], null, null, 0, 0);

        IReadOnlyList<MainWindow.SummaryLine> lines = MainWindow.BuildPeriodSummary(data, _ => null);

        Assert.Contains(new MainWindow.SummaryLine("Previous week", "No recorded estimate"), lines);
        Assert.Contains(new MainWindow.SummaryLine("Average session", "No sessions in this period yet"), lines);
        Assert.Contains(new MainWindow.SummaryLine("Top category", "Uncategorized · 00:45:00"), lines);
        Assert.Contains(new MainWindow.SummaryLine("Most active hour", "No hourly data yet"), lines);
        Assert.Contains(new MainWindow.SummaryLine("App switches", "No recorded data yet"), lines);
        Assert.Contains(new MainWindow.SummaryLine("Focus sessions", "None"), lines);
    }

    [Theory]
    [InlineData("Day", "2026-01-07", "2026-01-07", "2026-01-08", "2026-01-06")]
    [InlineData("Week", "2026-01-07", "2026-01-05", "2026-01-12", "2025-12-29")]
    [InlineData("Month", "2026-01-07", "2026-01-01", "2026-02-01", "2025-12-01")]
    public void PeriodsStartOnTheirFirstDayAndMoveByWholePeriods(string periodName, string day, string first,
        string end, string previous)
    {
        ReportPeriod period = Enum.Parse<ReportPeriod>(periodName);
        var (firstDay, endExclusive) = MainWindow.PeriodBounds(period, DateOnly.Parse(day));

        Assert.Equal(DateOnly.Parse(first), firstDay);
        Assert.Equal(DateOnly.Parse(end), endExclusive);
        Assert.Equal(DateOnly.Parse(previous), MainWindow.ShiftPeriod(period, firstDay, -1));
    }
}
