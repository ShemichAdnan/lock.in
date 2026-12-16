using LockIn.Desktop;
using LockIn.Desktop.Tracking;

namespace LockIn.Tests;

public sealed class TimelineTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 10, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void HidesShortEntriesButKeepsThemInTheSummary()
    {
        ActivitySegment[] segments =
        [
            new(Guid.NewGuid(), "editor", Start, Start.AddMinutes(25)),
            new(Guid.NewGuid(), "browser", Start.AddMinutes(25), Start.AddMinutes(25).AddSeconds(20)),
            new(Guid.NewGuid(), "editor", Start.AddMinutes(26), Start.AddMinutes(30))
        ];

        MainWindow.TimelineView view = MainWindow.BuildTimeline(segments, hideShortEntries: true, TimeZoneInfo.Utc,
            name => name == "editor" ? "Development" : null);

        Assert.Equal(
        [
            new MainWindow.TimelineRow("08:00:00", "08:25:00", "editor", "Development", "00:25:00"),
            new MainWindow.TimelineRow("08:26:00", "08:30:00", "editor", "Development", "00:04:00")
        ], view.Rows);
        Assert.Equal("3 entries · 00:29:20 estimated use", view.Summary);
        Assert.Equal("1 shorter entry is hidden.", view.HiddenNote);

        MainWindow.TimelineView all = MainWindow.BuildTimeline(segments, hideShortEntries: false, TimeZoneInfo.Utc, _ => null);
        Assert.Equal(3, all.Rows.Count);
        Assert.Equal("", all.HiddenNote);
    }

    [Fact]
    public void EmptyDayHasAClearMessage()
    {
        MainWindow.TimelineView view = MainWindow.BuildTimeline([], hideShortEntries: true, TimeZoneInfo.Utc, _ => null);

        Assert.Empty(view.Rows);
        Assert.Equal("No timeline recorded for this day.", view.Summary);
    }
}
