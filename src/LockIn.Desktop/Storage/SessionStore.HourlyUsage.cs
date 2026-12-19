using Microsoft.Data.Sqlite;

namespace LockIn.Desktop.Storage;

internal sealed partial class SessionStore
{
    public (int Hour, TimeSpan Estimated)? ReadPeakHour(DateOnly firstDay, DateOnly endExclusive)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT LocalHour, SUM(EstimatedTicks) AS Total
            FROM HourlyUsage
            WHERE LocalDay >= $start AND LocalDay < $end
            GROUP BY LocalHour
            ORDER BY Total DESC, LocalHour
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$start", firstDay.DayNumber);
        command.Parameters.AddWithValue("$end", endExclusive.DayNumber);
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetInt32(0), TimeSpan.FromTicks(reader.GetInt64(1))) : null;
    }

    public TimeSpan[]? ReadHourlyTotals(DateOnly firstDay, DateOnly endExclusive)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT LocalHour, SUM(EstimatedTicks)
            FROM HourlyUsage
            WHERE LocalDay >= $start AND LocalDay < $end
            GROUP BY LocalHour;
            """;
        command.Parameters.AddWithValue("$start", firstDay.DayNumber);
        command.Parameters.AddWithValue("$end", endExclusive.DayNumber);
        using var reader = command.ExecuteReader();
        TimeSpan[]? totals = null;
        while (reader.Read())
        {
            totals ??= new TimeSpan[24];
            totals[reader.GetInt32(0)] = TimeSpan.FromTicks(reader.GetInt64(1));
        }
        return totals;
    }

    private static void SaveHourlyUsage(SqliteCommand command,
        IReadOnlyDictionary<(DateOnly Day, int Hour), TimeSpan> hourlyUsage)
    {
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO HourlyUsage (LocalDay, LocalHour, EstimatedTicks) VALUES ($day, $hour, $ticks)
            ON CONFLICT (LocalDay, LocalHour)
            DO UPDATE SET EstimatedTicks = HourlyUsage.EstimatedTicks + excluded.EstimatedTicks;
            """;
        var day = command.Parameters.Add("$day", SqliteType.Integer);
        var hour = command.Parameters.Add("$hour", SqliteType.Integer);
        var ticks = command.Parameters.Add("$ticks", SqliteType.Integer);

        foreach (var (bucket, duration) in hourlyUsage)
        {
            day.Value = bucket.Day.DayNumber;
            hour.Value = bucket.Hour;
            ticks.Value = duration.Ticks;
            command.ExecuteNonQuery();
        }
    }
}
