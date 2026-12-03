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
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS ApplicationSessions (
                    Id TEXT PRIMARY KEY,
                    ProcessName TEXT NOT NULL,
                    StartedAtUtcTicks INTEGER NOT NULL,
                    DurationTicks INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_ApplicationSessions_StartedAt
                    ON ApplicationSessions (StartedAtUtcTicks);
                CREATE TABLE IF NOT EXISTS TrackingRuns (
                    Id TEXT PRIMARY KEY,
                    IdleTicks INTEGER NOT NULL
                );
                """;
            command.ExecuteNonQuery();
            command.CommandText = "PRAGMA user_version;";
            if (Convert.ToInt64(command.ExecuteScalar()) == 0)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationSessions ADD COLUMN ForegroundTicks INTEGER;
                    ALTER TABLE ApplicationSessions ADD COLUMN MediaTicks INTEGER;
                    ALTER TABLE ApplicationSessions ADD COLUMN EstimatedTicks INTEGER;
                    PRAGMA user_version = 1;
                    """;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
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
            SELECT Id, ProcessName, StartedAtUtcTicks, DurationTicks,
                ForegroundTicks, MediaTicks, EstimatedTicks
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
                TimeSpan.FromTicks(reader.GetInt64(3)),
                reader.IsDBNull(4) ? null : new SessionMetrics(
                    TimeSpan.FromTicks(reader.GetInt64(4)),
                    TimeSpan.FromTicks(reader.GetInt64(5)),
                    TimeSpan.FromTicks(reader.GetInt64(6)))));
        }

        return sessions;
    }

    public (TimeSpan Estimated, TimeSpan Idle) ReadTotals()
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COALESCE(SUM(EstimatedTicks), 0) FROM ApplicationSessions),
                   (SELECT COALESCE(SUM(IdleTicks), 0) FROM TrackingRuns);
            """;
        using var reader = command.ExecuteReader();
        reader.Read();
        return (TimeSpan.FromTicks(reader.GetInt64(0)), TimeSpan.FromTicks(reader.GetInt64(1)));
    }

    public void Save(IEnumerable<ApplicationSession> sessions, Guid runId, TimeSpan idleDuration)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ApplicationSessions
                (Id, ProcessName, StartedAtUtcTicks, DurationTicks, ForegroundTicks, MediaTicks, EstimatedTicks)
            VALUES ($id, $name, $startedAt, $duration, $foreground, $media, $estimated)
            ON CONFLICT (Id) DO UPDATE SET DurationTicks = excluded.DurationTicks,
                ForegroundTicks = excluded.ForegroundTicks, MediaTicks = excluded.MediaTicks,
                EstimatedTicks = excluded.EstimatedTicks;
            """;
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var name = command.Parameters.Add("$name", SqliteType.Text);
        var startedAt = command.Parameters.Add("$startedAt", SqliteType.Integer);
        var duration = command.Parameters.Add("$duration", SqliteType.Integer);
        var foreground = command.Parameters.Add("$foreground", SqliteType.Integer);
        var media = command.Parameters.Add("$media", SqliteType.Integer);
        var estimated = command.Parameters.Add("$estimated", SqliteType.Integer);

        foreach (ApplicationSession session in sessions)
        {
            id.Value = session.Id.ToString("N");
            name.Value = session.ProcessName;
            startedAt.Value = session.StartedAt.UtcTicks;
            duration.Value = session.Duration.Ticks;
            foreground.Value = (object?)session.Metrics?.Foreground.Ticks ?? DBNull.Value;
            media.Value = (object?)session.Metrics?.Media.Ticks ?? DBNull.Value;
            estimated.Value = (object?)session.Metrics?.Estimated.Ticks ?? DBNull.Value;
            command.ExecuteNonQuery();
        }

        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO TrackingRuns (Id, IdleTicks) VALUES ($id, $idle)
            ON CONFLICT (Id) DO UPDATE SET IdleTicks = excluded.IdleTicks;
            """;
        command.Parameters.AddWithValue("$id", runId.ToString("N"));
        command.Parameters.AddWithValue("$idle", idleDuration.Ticks);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public void Dispose()
    {
        connection.Dispose();
        writerLock.Dispose();
    }
}
