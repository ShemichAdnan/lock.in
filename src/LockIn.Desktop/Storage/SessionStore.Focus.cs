using LockIn.Desktop.Tracking;

namespace LockIn.Desktop.Storage;

internal sealed partial class SessionStore
{
    public void SaveFocusSession(FocusSessionResult session)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO FocusSessions (Id, StartedAtUtcTicks, PlannedTicks, ElapsedTicks, Completed)
            VALUES ($id, $start, $planned, $elapsed, $completed)
            ON CONFLICT (Id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", session.Id.ToString("N"));
        command.Parameters.AddWithValue("$start", session.StartedAt.UtcTicks);
        command.Parameters.AddWithValue("$planned", session.Planned.Ticks);
        command.Parameters.AddWithValue("$elapsed", session.Elapsed.Ticks);
        command.Parameters.AddWithValue("$completed", session.Completed);
        command.ExecuteNonQuery();
    }

    public (long Total, long Completed) ReadFocusTotals(DateOnly firstDay, DateOnly endExclusive, TimeZoneInfo zone)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*), COUNT(CASE WHEN Completed = 1 THEN 1 END)
            FROM FocusSessions
            WHERE StartedAtUtcTicks >= $start AND StartedAtUtcTicks < $end;
            """;
        command.Parameters.AddWithValue("$start", LocalDay.StartUtc(firstDay, zone).UtcTicks);
        command.Parameters.AddWithValue("$end", LocalDay.StartUtc(endExclusive, zone).UtcTicks);
        using var reader = command.ExecuteReader();
        reader.Read();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    public FocusHistory ReadFocusHistory(int limit)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*), COUNT(CASE WHEN Completed = 1 THEN 1 END),
                   COALESCE(SUM(CASE WHEN Completed = 1 THEN ElapsedTicks ELSE 0 END), 0)
            FROM FocusSessions;
            SELECT Id, StartedAtUtcTicks, PlannedTicks, ElapsedTicks, Completed
            FROM FocusSessions ORDER BY StartedAtUtcTicks DESC, Id LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        reader.Read();
        long total = reader.GetInt64(0);
        long completed = reader.GetInt64(1);
        TimeSpan completedTime = TimeSpan.FromTicks(reader.GetInt64(2));

        reader.NextResult();
        var sessions = new List<FocusSessionResult>();
        while (reader.Read())
        {
            sessions.Add(new(Guid.Parse(reader.GetString(0)), new DateTimeOffset(reader.GetInt64(1), TimeSpan.Zero),
                TimeSpan.FromTicks(reader.GetInt64(2)), TimeSpan.FromTicks(reader.GetInt64(3)), reader.GetBoolean(4)));
        }
        return new(total, completed, completedTime, sessions);
    }
}

internal sealed record FocusHistory(long Total, long Completed, TimeSpan CompletedTime, IReadOnlyList<FocusSessionResult> Sessions);
