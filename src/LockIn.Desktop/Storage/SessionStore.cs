using System.IO;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop.Storage;

internal sealed class SessionStore : IDisposable
{
    private readonly FileStream writerLock;
    private readonly SqliteConnection connection;

    public SessionStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        writerLock = File.Open(databasePath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString());

        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS ApplicationSessions (
                    Id TEXT PRIMARY KEY,
                    ProcessName TEXT NOT NULL,
                    StartedAtUtcTicks INTEGER NOT NULL,
                    DurationTicks INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_ApplicationSessions_StartedAt
                    ON ApplicationSessions (StartedAtUtcTicks);
                """;
            command.ExecuteNonQuery();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public IReadOnlyList<ApplicationSession> ReadRecent(int limit)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, ProcessName, StartedAtUtcTicks, DurationTicks
            FROM ApplicationSessions
            ORDER BY StartedAtUtcTicks DESC, Id
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var sessions = new List<ApplicationSession>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            sessions.Add(new(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                new DateTimeOffset(reader.GetInt64(2), TimeSpan.Zero),
                TimeSpan.FromTicks(reader.GetInt64(3))));
        }

        return sessions;
    }

    public void Save(IEnumerable<ApplicationSession> sessions)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ApplicationSessions (Id, ProcessName, StartedAtUtcTicks, DurationTicks)
            VALUES ($id, $name, $startedAt, $duration)
            ON CONFLICT (Id) DO UPDATE SET DurationTicks = excluded.DurationTicks;
            """;
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var name = command.Parameters.Add("$name", SqliteType.Text);
        var startedAt = command.Parameters.Add("$startedAt", SqliteType.Integer);
        var duration = command.Parameters.Add("$duration", SqliteType.Integer);

        foreach (ApplicationSession session in sessions)
        {
            id.Value = session.Id.ToString("N");
            name.Value = session.ProcessName;
            startedAt.Value = session.StartedAt.UtcTicks;
            duration.Value = session.Duration.Ticks;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void Dispose()
    {
        connection.Dispose();
        writerLock.Dispose();
    }
}
