using LockIn.Desktop;
using LockIn.Desktop.Storage;

namespace LockIn.Tests;

public sealed class WeeklySummaryTests
{
    private static readonly DateOnly Monday = new(2026, 1, 5);

    [Fact]
    public void SummarizesTheWeekFromRecordedEstimates()
    {
        var week = new PeriodUsage(
        [
            new("editor", TimeSpan.FromHours(4), TimeSpan.FromHours(3)),
            new("game", TimeSpan.FromHours(2), TimeSpan.FromHours(2)),
            new("chat", TimeSpan.FromHours(1), TimeSpan.FromMinutes(30)),
            new("notes", TimeSpan.FromHours(1), TimeSpan.FromMinutes(10))
        ], TimeSpan.FromMinutes(340), HasIncompleteEstimates: false);
        var previous = new PeriodUsage([new("editor", TimeSpan.FromHours(5), TimeSpan.FromHours(5))], TimeSpan.FromHours(5), false);
        TimeSpan?[] daily = [TimeSpan.FromHours(2), null, TimeSpan.FromMinutes(220), TimeSpan.Zero, null, null, null];
        var data = new MainWindow.WeeklySummaryData(Monday, InProgress: false, week, previous, daily,
            (21, TimeSpan.FromMinutes(90)), 140, FocusTotal: 4, FocusCompleted: 3);

        MainWindow.WeeklySummaryView view = MainWindow.BuildWeeklySummary(data,
            name => name is "editor" or "notes" ? "Development" : name == "game" ? "Gaming" : null);

        Assert.Equal(
        [
            new MainWindow.WeeklySummaryLine("Total estimated use", "05:40:00"),
            new MainWindow.WeeklySummaryLine("Compared with the week before", "00:40:00 more"),
            new MainWindow.WeeklySummaryLine("Active days", "2 of 7"),
            new MainWindow.WeeklySummaryLine("Daily average on active days", "02:50:00"),
            new MainWindow.WeeklySummaryLine("Busiest day", "Wednesday · 03:40:00"),
            new MainWindow.WeeklySummaryLine("Top applications", "editor 03:00:00, game 02:00:00, chat 00:30:00"),
            new MainWindow.WeeklySummaryLine("Top category", "Development · 03:10:00"),
            new MainWindow.WeeklySummaryLine("Most active hour", "21:00–22:00 · 01:30:00"),
            new MainWindow.WeeklySummaryLine("App switches", "140"),
            new MainWindow.WeeklySummaryLine("Focus sessions", "3 of 4 completed")
        ], view.Lines);
        Assert.Equal("", view.Note);
    }

    [Fact]
    public void WeekWithoutEstimatesShowsOnlyAMessage()
    {
        var empty = new PeriodUsage([], TimeSpan.Zero, false);
        var data = new MainWindow.WeeklySummaryData(Monday, InProgress: true, empty, empty, new TimeSpan?[7], null, null, 0, 0);

        MainWindow.WeeklySummaryView view = MainWindow.BuildWeeklySummary(data, _ => null);

        Assert.EndsWith("(so far)", view.Title);
        Assert.Empty(view.Lines);
        Assert.Equal("No recorded estimate for this week.", view.Note);
    }

    [Fact]
    public void MissingDataIsDescribedInsteadOfShownAsZero()
    {
        var week = new PeriodUsage([new("editor", TimeSpan.FromHours(1), TimeSpan.FromMinutes(45))], TimeSpan.FromMinutes(45), true);
        var data = new MainWindow.WeeklySummaryData(Monday, InProgress: false, week, new PeriodUsage([], TimeSpan.Zero, false),
            [TimeSpan.FromMinutes(45), null, null, null, null, null, null], null, null, 0, 0);

        MainWindow.WeeklySummaryView view = MainWindow.BuildWeeklySummary(data, _ => null);

        Assert.Contains(new MainWindow.WeeklySummaryLine("Compared with the week before", "No recorded estimate for the week before"), view.Lines);
        Assert.Contains(new MainWindow.WeeklySummaryLine("Top category", "Uncategorized · 00:45:00"), view.Lines);
        Assert.Contains(new MainWindow.WeeklySummaryLine("Most active hour", "No hourly data yet"), view.Lines);
        Assert.Contains(new MainWindow.WeeklySummaryLine("App switches", "No recorded data yet"), view.Lines);
        Assert.Contains(new MainWindow.WeeklySummaryLine("Focus sessions", "None"), view.Lines);
        Assert.Equal("Some saved sessions have no estimate for this week and are excluded from the totals.", view.Note);
    }
}
