using System.Windows;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private static readonly TimeSpan ShortTimelineEntry = TimeSpan.FromMinutes(1);

    private DateOnly SelectedTimelineDate => TimelineDate.SelectedDate is DateTime selected
        ? DateOnly.FromDateTime(selected)
        : DateOnly.FromDateTime(DateTime.Today);

    internal static TimelineView BuildTimeline(IReadOnlyList<ActivitySegment> segments, bool hideShortEntries,
        TimeZoneInfo zone, Func<string, string?> categoryOf)
    {
        ActivitySegment[] visible = hideShortEntries
            ? segments.Where(segment => segment.Duration >= ShortTimelineEntry).ToArray()
            : segments.ToArray();
        TimelineRow[] rows = visible
            .Select(segment => new TimelineRow(
                TimeZoneInfo.ConvertTime(segment.StartedAt, zone).ToString("HH:mm:ss"),
                TimeZoneInfo.ConvertTime(segment.EndedAt, zone).ToString("HH:mm:ss"),
                segment.ProcessName, categoryOf(segment.ProcessName), FormatDuration(segment.Duration)))
            .ToArray();
        TimeSpan total = TimeSpan.FromTicks(segments.Sum(segment => segment.Duration.Ticks));
        string summary = segments.Count == 0
            ? "No timeline recorded for this day."
            : $"{segments.Count:N0} {(segments.Count == 1 ? "entry" : "entries")} · {FormatDuration(total)} estimated use";
        int hidden = segments.Count - visible.Length;
        string hiddenNote = hidden > 0
            ? $"{hidden:N0} shorter {(hidden == 1 ? "entry is" : "entries are")} hidden."
            : "";
        return new(rows, summary, hiddenNote);
    }

    private void TimelineOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            RefreshTimeline();
        }
    }

    private void RefreshTimeline()
    {
        DateOnly day = SelectedTimelineDate;
        try
        {
            TimelineView view = BuildTimeline(sessionStore.ReadTimeline(day, TimeZoneInfo.Local),
                TimelineHideShort.IsChecked == true, TimeZoneInfo.Local,
                name => applicationClassifications.GetValueOrDefault(name).Category);
            TimelineEntries.ItemsSource = view.Rows;
            TimelineSummary.Text = view.Summary;
            TimelineStatus.Text = view.HiddenNote;
        }
        catch (SqliteException)
        {
            TimelineEntries.ItemsSource = null;
            TimelineSummary.Text = "";
            TimelineStatus.Text = "Could not load the timeline for this day.";
        }
    }

    internal sealed record TimelineView(IReadOnlyList<TimelineRow> Rows, string Summary, string HiddenNote);
    internal sealed record TimelineRow(string Start, string End, string Application, string? Category, string Duration);
}
