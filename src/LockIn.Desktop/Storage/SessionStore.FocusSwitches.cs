using Microsoft.Data.Sqlite;

namespace LockIn.Desktop.Storage;

internal sealed partial class SessionStore
{
    public long? ReadFocusSwitches(DateOnly firstDay, DateOnly endExclusive)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SUM(SwitchCount)
            FROM DailyFocusSwitches
            WHERE LocalDay >= $start AND LocalDay < $end;
            """;
        command.Parameters.AddWithValue("$start", firstDay.DayNumber);
        command.Parameters.AddWithValue("$end", endExclusive.DayNumber);
        return command.ExecuteScalar() is long count ? count : null;
    }

    private static void SaveFocusSwitches(SqliteCommand command, IReadOnlyDictionary<DateOnly, int> focusSwitches)
    {
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO DailyFocusSwitches (LocalDay, SwitchCount) VALUES ($day, $count)
            ON CONFLICT (LocalDay)
            DO UPDATE SET SwitchCount = DailyFocusSwitches.SwitchCount + excluded.SwitchCount;
            """;
        var day = command.Parameters.Add("$day", SqliteType.Integer);
        var count = command.Parameters.Add("$count", SqliteType.Integer);

        foreach (var (date, switches) in focusSwitches)
        {
            day.Value = date.DayNumber;
            count.Value = switches;
            command.ExecuteNonQuery();
        }
    }
}
