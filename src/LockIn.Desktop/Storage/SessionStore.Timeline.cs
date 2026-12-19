using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop.Storage;

internal sealed partial class SessionStore
{
    public IReadOnlyList<ActivitySegment> ReadTimeline(DateOnly day, TimeZoneInfo zone) =>
        ReadTimeline(day, day.AddDays(1), zone);

    public IReadOnlyList<ActivitySegment> ReadTimeline(DateOnly firstDay, DateOnly endExclusive, TimeZoneInfo zone)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProcessName, StartedAtUtcTicks, EndedAtUtcTicks
            FROM ActivitySegments
            WHERE StartedAtUtcTicks >= $start AND StartedAtUtcTicks < $end
            ORDER BY StartedAtUtcTicks, Id;
            """;
        command.Parameters.AddWithValue("$start", LocalDay.StartUtc(firstDay, zone).UtcTicks);
        command.Parameters.AddWithValue("$end", LocalDay.StartUtc(endExclusive, zone).UtcTicks);

        var segments = new List<ActivitySegment>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            segments.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1),
                new DateTimeOffset(reader.GetInt64(2), TimeSpan.Zero),
                new DateTimeOffset(reader.GetInt64(3), TimeSpan.Zero)));
        }
        return segments;
    }

    private static void SaveSegments(SqliteCommand command, IEnumerable<ActivitySegment> segments)
    {
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO ActivitySegments (Id, ProcessName, StartedAtUtcTicks, EndedAtUtcTicks)
            VALUES ($id, $name, $start, $end)
            ON CONFLICT (Id) DO UPDATE SET EndedAtUtcTicks = excluded.EndedAtUtcTicks;
            """;
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var name = command.Parameters.Add("$name", SqliteType.Text);
        var start = command.Parameters.Add("$start", SqliteType.Integer);
        var end = command.Parameters.Add("$end", SqliteType.Integer);

        foreach (ActivitySegment segment in segments)
        {
            id.Value = segment.Id.ToString("N");
            name.Value = segment.ProcessName;
            start.Value = segment.StartedAt.UtcTicks;
            end.Value = segment.EndedAt.UtcTicks;
            command.ExecuteNonQuery();
        }
    }
}
