using System.IO;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop.Storage;

internal sealed partial class SessionStore : IDisposable
{
    public const int MaximumDailyLimitMinutes = 24 * 60;
    public const int QuickExtensionMinutes = 15;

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
                CREATE TABLE IF NOT EXISTS ApplicationCategories (
                    ProcessKey TEXT PRIMARY KEY,
                    Category TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS ApplicationLimits (
                    ProcessKey TEXT PRIMARY KEY,
                    DailyMinutes INTEGER NOT NULL CHECK (DailyMinutes BETWEEN 1 AND 1440)
                );
                CREATE TABLE IF NOT EXISTS ApplicationLimitAlerts (
                    ProcessKey TEXT NOT NULL,
                    LocalDay INTEGER NOT NULL,
                    AlertLevel INTEGER NOT NULL,
                    PRIMARY KEY (ProcessKey, LocalDay)
                );
                """;
            command.ExecuteNonQuery();
            command.CommandText = "PRAGMA user_version;";
            long version = Convert.ToInt64(command.ExecuteScalar());
            if (version == 0)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationSessions ADD COLUMN ForegroundTicks INTEGER;
                    ALTER TABLE ApplicationSessions ADD COLUMN MediaTicks INTEGER;
                    ALTER TABLE ApplicationSessions ADD COLUMN EstimatedTicks INTEGER;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 2)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationSessions ADD COLUMN EndedAtUtcTicks INTEGER;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 3)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationCategories ADD COLUMN ProductivityLabel TEXT;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 4)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationCategories ADD COLUMN IsExcluded INTEGER NOT NULL DEFAULT 0;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 5)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationLimits ADD COLUMN OverrideDay INTEGER;
                    ALTER TABLE ApplicationLimits ADD COLUMN ExtraMinutes INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE ApplicationLimits ADD COLUMN IsPaused INTEGER NOT NULL DEFAULT 0;
                    PRAGMA user_version = 5;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 6)
            {
                command.CommandText = """
                    ALTER TABLE ApplicationLimitAlerts ADD COLUMN QuickExtensionUsed INTEGER NOT NULL DEFAULT 0;
                    CREATE TRIGGER ResetAlertsAfterBaseLimitChange
                    AFTER UPDATE OF DailyMinutes ON ApplicationLimits
                    WHEN OLD.DailyMinutes <> NEW.DailyMinutes
                    BEGIN
                        UPDATE ApplicationLimitAlerts SET AlertLevel = 0 WHERE ProcessKey = NEW.ProcessKey;
                    END;
                    CREATE TRIGGER ResetAlertsAfterLimitRemoval
                    AFTER DELETE ON ApplicationLimits
                    BEGIN
                        UPDATE ApplicationLimitAlerts SET AlertLevel = 0 WHERE ProcessKey = OLD.ProcessKey;
                    END;
                    CREATE TRIGGER ResetAlertsAfterExtension
                    AFTER UPDATE OF ExtraMinutes ON ApplicationLimits
                    WHEN MIN(1440, NEW.DailyMinutes + NEW.ExtraMinutes) <>
                         MIN(1440, OLD.DailyMinutes + CASE WHEN OLD.OverrideDay = NEW.OverrideDay THEN OLD.ExtraMinutes ELSE 0 END)
                    BEGIN
                        UPDATE ApplicationLimitAlerts SET AlertLevel = 0
                        WHERE ProcessKey = NEW.ProcessKey AND LocalDay = NEW.OverrideDay;
                    END;
                    PRAGMA user_version = 6;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 7)
            {
                command.CommandText = """
                    CREATE TABLE CategoryLimits (
                        CategoryKey TEXT PRIMARY KEY,
                        CategoryName TEXT NOT NULL,
                        DailyMinutes INTEGER NOT NULL CHECK (DailyMinutes BETWEEN 1 AND 1440),
                        OverrideDay INTEGER,
                        ExtraMinutes INTEGER NOT NULL DEFAULT 0,
                        IsPaused INTEGER NOT NULL DEFAULT 0
                    );
                    CREATE TABLE CategoryLimitAlerts (
                        CategoryKey TEXT NOT NULL,
                        LocalDay INTEGER NOT NULL,
                        AlertLevel INTEGER NOT NULL,
                        QuickExtensionUsed INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CategoryKey, LocalDay)
                    );
                    CREATE TRIGGER ResetCategoryAlertsAfterBaseChange
                    AFTER UPDATE OF DailyMinutes ON CategoryLimits
                    WHEN OLD.DailyMinutes <> NEW.DailyMinutes
                    BEGIN
                        UPDATE CategoryLimitAlerts SET AlertLevel = 0 WHERE CategoryKey = NEW.CategoryKey;
                    END;
                    CREATE TRIGGER ResetCategoryAlertsAfterRemoval
                    AFTER DELETE ON CategoryLimits
                    BEGIN
                        UPDATE CategoryLimitAlerts SET AlertLevel = 0 WHERE CategoryKey = OLD.CategoryKey;
                    END;
                    CREATE TRIGGER ResetCategoryAlertsAfterExtension
                    AFTER UPDATE OF ExtraMinutes ON CategoryLimits
                    WHEN MIN(1440, NEW.DailyMinutes + NEW.ExtraMinutes) <>
                         MIN(1440, OLD.DailyMinutes + CASE WHEN OLD.OverrideDay = NEW.OverrideDay THEN OLD.ExtraMinutes ELSE 0 END)
                    BEGIN
                        UPDATE CategoryLimitAlerts SET AlertLevel = 0
                        WHERE CategoryKey = NEW.CategoryKey AND LocalDay = NEW.OverrideDay;
                    END;
                    PRAGMA user_version = 7;
                    """;
                command.ExecuteNonQuery();
            }
            if (version < 8)
            {
                command.CommandText = """
                    CREATE TABLE FocusSessions (
                        Id TEXT PRIMARY KEY,
                        StartedAtUtcTicks INTEGER NOT NULL,
                        PlannedTicks INTEGER NOT NULL CHECK (PlannedTicks > 0),
                        ElapsedTicks INTEGER NOT NULL CHECK (ElapsedTicks BETWEEN 0 AND PlannedTicks),
                        Completed INTEGER NOT NULL CHECK (Completed IN (0, 1))
                    );
                    CREATE INDEX IX_FocusSessions_StartedAt ON FocusSessions (StartedAtUtcTicks);
                    PRAGMA user_version = 8;
                    """;
                command.ExecuteNonQuery();
            }
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS HourlyUsage (
                    LocalDay INTEGER NOT NULL,
                    LocalHour INTEGER NOT NULL CHECK (LocalHour BETWEEN 0 AND 23),
                    EstimatedTicks INTEGER NOT NULL,
                    PRIMARY KEY (LocalDay, LocalHour)
                );
                CREATE TABLE IF NOT EXISTS DailyFocusSwitches (
                    LocalDay INTEGER PRIMARY KEY,
                    SwitchCount INTEGER NOT NULL CHECK (SwitchCount >= 0)
                );
                CREATE TABLE IF NOT EXISTS ActivitySegments (
                    Id TEXT PRIMARY KEY,
                    ProcessName TEXT NOT NULL,
                    StartedAtUtcTicks INTEGER NOT NULL,
                    EndedAtUtcTicks INTEGER NOT NULL CHECK (EndedAtUtcTicks >= StartedAtUtcTicks)
                );
                CREATE INDEX IF NOT EXISTS IX_ActivitySegments_StartedAt
                    ON ActivitySegments (StartedAtUtcTicks);
                """;
            command.ExecuteNonQuery();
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
                ForegroundTicks, MediaTicks, EstimatedTicks, EndedAtUtcTicks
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
                    TimeSpan.FromTicks(reader.GetInt64(6))),
                reader.IsDBNull(7) ? null : new DateTimeOffset(reader.GetInt64(7), TimeSpan.Zero)));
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

    public IReadOnlyList<string> ReadTrackedApplications()
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT ProcessName FROM ApplicationSessions;";
        using var reader = command.ExecuteReader();
        var applications = new List<string>();
        while (reader.Read())
        {
            applications.Add(reader.GetString(0));
        }
        return applications;
    }

    public Dictionary<string, ApplicationClassification> ReadApplicationClassifications()
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ProcessKey, Category, ProductivityLabel, IsExcluded FROM ApplicationCategories;";
        using var reader = command.ExecuteReader();
        var classifications = new Dictionary<string, ApplicationClassification>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            string category = reader.GetString(1);
            classifications.Add(reader.GetString(0), new(
                category.Length == 0 ? null : category,
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetBoolean(3)));
        }
        return classifications;
    }

    public ApplicationClassification SetApplicationClassification(
        string processName, string category, string productivityLabel, bool isExcluded)
    {
        category = category.Trim();
        productivityLabel = productivityLabel.Trim();
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$process", processName.ToUpperInvariant());

        if (category.Length == 0 && productivityLabel.Length == 0 && !isExcluded)
        {
            command.CommandText = "DELETE FROM ApplicationCategories WHERE ProcessKey = $process;";
        }
        else
        {
            command.CommandText = """
                INSERT INTO ApplicationCategories (ProcessKey, Category, ProductivityLabel, IsExcluded)
                VALUES ($process, $category, $label, $excluded)
                ON CONFLICT (ProcessKey) DO UPDATE SET Category = excluded.Category,
                    ProductivityLabel = excluded.ProductivityLabel,
                    IsExcluded = excluded.IsExcluded;
                """;
            command.Parameters.AddWithValue("$category", category);
            command.Parameters.AddWithValue("$label", productivityLabel.Length == 0 ? (object)DBNull.Value : productivityLabel);
            command.Parameters.AddWithValue("$excluded", isExcluded);
        }

        command.ExecuteNonQuery();
        return new(category.Length == 0 ? null : category, productivityLabel.Length == 0 ? null : productivityLabel, isExcluded);
    }

    public Dictionary<string, ApplicationLimit> ReadApplicationLimits(DateOnly day, LimitScope scope = LimitScope.Application)
    {
        var (table, _, key) = LimitTables(scope);
        using var command = connection.CreateCommand();
        string nameColumn = scope == LimitScope.Category ? "CategoryName" : key;
        command.CommandText = $"""
            SELECT {nameColumn}, DailyMinutes,
                   CASE WHEN OverrideDay = $day THEN ExtraMinutes ELSE 0 END,
                   CASE WHEN OverrideDay = $day THEN IsPaused ELSE 0 END
            FROM {table};
            """;
        command.Parameters.AddWithValue("$day", day.DayNumber);
        using var reader = command.ExecuteReader();
        var limits = new Dictionary<string, ApplicationLimit>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            limits.Add(reader.GetString(0), new(reader.GetInt32(1), reader.GetInt32(2), reader.GetBoolean(3)));
        }
        return limits;
    }

    public void SetApplicationLimitOverride(string processName, DateOnly day, int extraMinutes, bool isPaused,
        LimitScope scope = LimitScope.Application)
    {
        if (extraMinutes is < 0 or > MaximumDailyLimitMinutes)
        {
            throw new ArgumentOutOfRangeException(nameof(extraMinutes));
        }

        WriteApplicationLimitOverride(processName, day, extraMinutes, isPaused, scope);
    }

    private void WriteApplicationLimitOverride(string processName, DateOnly day, int extraMinutes, bool isPaused,
        LimitScope scope, SqliteTransaction? transaction = null)
    {
        var (table, _, key) = LimitTables(scope);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            UPDATE {table}
            SET OverrideDay = $day, ExtraMinutes = $extra, IsPaused = $paused
            WHERE {key} = $process;
            """;
        command.Parameters.AddWithValue("$process", processName.ToUpperInvariant());
        command.Parameters.AddWithValue("$day", day.DayNumber);
        command.Parameters.AddWithValue("$extra", extraMinutes);
        command.Parameters.AddWithValue("$paused", isPaused);
        command.ExecuteNonQuery();
    }

    public void SetApplicationLimit(string processName, int? dailyMinutes, LimitScope scope = LimitScope.Application)
    {
        if (dailyMinutes is < 1 or > MaximumDailyLimitMinutes)
        {
            throw new ArgumentOutOfRangeException(nameof(dailyMinutes));
        }

        var (table, _, key) = LimitTables(scope);
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$process", processName.ToUpperInvariant());
        if (dailyMinutes is int minutes)
        {
            command.CommandText = scope == LimitScope.Category ? """
                INSERT INTO CategoryLimits (CategoryKey, CategoryName, DailyMinutes) VALUES ($process, $name, $minutes)
                ON CONFLICT (CategoryKey) DO UPDATE SET DailyMinutes = excluded.DailyMinutes;
                """ : $"""
                INSERT INTO {table} ({key}, DailyMinutes) VALUES ($process, $minutes)
                ON CONFLICT ({key}) DO UPDATE SET DailyMinutes = excluded.DailyMinutes;
                """;
            if (scope == LimitScope.Category)
            {
                command.Parameters.AddWithValue("$name", processName);
            }
            command.Parameters.AddWithValue("$minutes", minutes);
        }
        else
        {
            command.CommandText = $"DELETE FROM {table} WHERE {key} = $process;";
        }
        command.ExecuteNonQuery();
    }

    public bool RecordDailyLimitAlert(string processName, DateOnly day, DailyLimitAlertLevel level,
        LimitScope scope = LimitScope.Application)
    {
        if (level == DailyLimitAlertLevel.None)
        {
            return false;
        }

        var (_, table, key) = LimitTables(scope);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO {table} ({key}, LocalDay, AlertLevel) VALUES ($process, $day, $level)
            ON CONFLICT ({key}, LocalDay) DO UPDATE SET AlertLevel = excluded.AlertLevel
            WHERE {table}.AlertLevel < excluded.AlertLevel;
            """;
        command.Parameters.AddWithValue("$process", processName.ToUpperInvariant());
        command.Parameters.AddWithValue("$day", day.DayNumber);
        command.Parameters.AddWithValue("$level", (int)level);
        return command.ExecuteNonQuery() > 0;
    }

    public bool CanQuickExtendLimit(string processName, DateOnly day, ApplicationLimit limit, LimitScope scope)
    {
        if (limit.IsPaused || limit.EffectiveMinutes > MaximumDailyLimitMinutes - QuickExtensionMinutes)
        {
            return false;
        }

        var (_, table, key) = LimitTables(scope);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT 1 FROM {table}
            WHERE {key} = $process AND LocalDay = $day AND AlertLevel = $reached AND QuickExtensionUsed = 0;
            """;
        command.Parameters.AddWithValue("$process", processName.ToUpperInvariant());
        command.Parameters.AddWithValue("$day", day.DayNumber);
        command.Parameters.AddWithValue("$reached", (int)DailyLimitAlertLevel.Reached);
        return command.ExecuteScalar() is not null;
    }

    public bool TryQuickExtendLimit(string processName, DateOnly day, int expectedMinutes,
        LimitScope scope = LimitScope.Application)
    {
        if (!ReadApplicationLimits(day, scope).TryGetValue(processName, out ApplicationLimit limit) ||
            limit.EffectiveMinutes != expectedMinutes || !CanQuickExtendLimit(processName, day, limit, scope))
        {
            return false;
        }

        var (_, table, key) = LimitTables(scope);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            UPDATE {table} SET QuickExtensionUsed = 1
            WHERE {key} = $process AND LocalDay = $day AND QuickExtensionUsed = 0;
            """;
        command.Parameters.AddWithValue("$process", processName.ToUpperInvariant());
        command.Parameters.AddWithValue("$day", day.DayNumber);
        if (command.ExecuteNonQuery() == 0)
        {
            return false;
        }

        WriteApplicationLimitOverride(processName, day, limit.ExtraMinutes + QuickExtensionMinutes, false, scope, transaction);
        transaction.Commit();
        return true;
    }

    private static (string Limits, string Alerts, string Key) LimitTables(LimitScope scope) => scope == LimitScope.Category
        ? ("CategoryLimits", "CategoryLimitAlerts", "CategoryKey")
        : ("ApplicationLimits", "ApplicationLimitAlerts", "ProcessKey");

    public PeriodUsage ReadUsage(DateOnly firstDay, DateOnly endExclusive, TimeZoneInfo zone)
    {
        long start = LocalDay.StartUtc(firstDay, zone).UtcTicks;
        long end = LocalDay.StartUtc(endExclusive, zone).UtcTicks;
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ProcessName, StartedAtUtcTicks, DurationTicks, EstimatedTicks,
                   COALESCE(EndedAtUtcTicks, StartedAtUtcTicks + DurationTicks)
            FROM ApplicationSessions
            WHERE StartedAtUtcTicks < $end AND DurationTicks > 0
              AND COALESCE(EndedAtUtcTicks, StartedAtUtcTicks + DurationTicks) > $start;
            """;
        command.Parameters.AddWithValue("$start", start);
        command.Parameters.AddWithValue("$end", end);

        var byApp = new Dictionary<string, (long Open, long Estimated, bool HasEstimate, int Sessions, long SessionTicks)>(
            StringComparer.OrdinalIgnoreCase);
        bool hasIncompleteEstimates = false;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string name = reader.GetString(0);
            long startedAt = reader.GetInt64(1);
            long duration = reader.GetInt64(2);
            long endedAt = reader.GetInt64(4);
            bool withinPeriod = startedAt >= start && endedAt <= end;
            long open = withinPeriod
                ? duration
                : (long)((decimal)duration * (Math.Min(endedAt, end) - Math.Max(startedAt, start)) / (endedAt - startedAt));
            bool hasEstimate = withinPeriod && !reader.IsDBNull(3);
            long estimated = hasEstimate ? reader.GetInt64(3) : 0;
            hasIncompleteEstimates |= !hasEstimate;
            var existing = byApp.GetValueOrDefault(name);
            byApp[name] = (existing.Open + open, existing.Estimated + estimated, existing.HasEstimate || hasEstimate,
                existing.Sessions + (withinPeriod ? 1 : 0), existing.SessionTicks + (withinPeriod ? duration : 0));
        }

        var apps = byApp
            .OrderByDescending(entry => entry.Value.Estimated)
            .ThenByDescending(entry => entry.Value.Open)
            .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new ApplicationUsage(entry.Key, TimeSpan.FromTicks(entry.Value.Open),
                entry.Value.HasEstimate ? TimeSpan.FromTicks(entry.Value.Estimated) : null,
                AverageSession(entry.Value.SessionTicks, entry.Value.Sessions)))
            .ToArray();
        int sessions = byApp.Values.Sum(value => value.Sessions);
        return new PeriodUsage(apps, TimeSpan.FromTicks(byApp.Values.Sum(value => value.Estimated)), hasIncompleteEstimates,
            sessions, AverageSession(byApp.Values.Sum(value => value.SessionTicks), sessions));
    }

    private static TimeSpan? AverageSession(long totalTicks, int sessions) =>
        sessions > 0 ? TimeSpan.FromTicks(totalTicks / sessions) : null;

    public void Save(IEnumerable<ApplicationSession> sessions, Guid runId, TimeSpan idleDuration,
        IReadOnlyDictionary<(DateOnly Day, int Hour), TimeSpan>? hourlyUsage = null,
        IReadOnlyDictionary<DateOnly, int>? focusSwitches = null,
        IReadOnlyCollection<ActivitySegment>? segments = null)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ApplicationSessions
                (Id, ProcessName, StartedAtUtcTicks, DurationTicks, ForegroundTicks, MediaTicks, EstimatedTicks, EndedAtUtcTicks)
            VALUES ($id, $name, $startedAt, $duration, $foreground, $media, $estimated, $endedAt)
            ON CONFLICT (Id) DO UPDATE SET DurationTicks = excluded.DurationTicks,
                ForegroundTicks = excluded.ForegroundTicks, MediaTicks = excluded.MediaTicks,
                EstimatedTicks = excluded.EstimatedTicks, EndedAtUtcTicks = excluded.EndedAtUtcTicks;
            """;
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var name = command.Parameters.Add("$name", SqliteType.Text);
        var startedAt = command.Parameters.Add("$startedAt", SqliteType.Integer);
        var duration = command.Parameters.Add("$duration", SqliteType.Integer);
        var foreground = command.Parameters.Add("$foreground", SqliteType.Integer);
        var media = command.Parameters.Add("$media", SqliteType.Integer);
        var estimated = command.Parameters.Add("$estimated", SqliteType.Integer);
        var endedAt = command.Parameters.Add("$endedAt", SqliteType.Integer);

        foreach (ApplicationSession session in sessions)
        {
            id.Value = session.Id.ToString("N");
            name.Value = session.ProcessName;
            startedAt.Value = session.StartedAt.UtcTicks;
            duration.Value = session.Duration.Ticks;
            foreground.Value = (object?)session.Metrics?.Foreground.Ticks ?? DBNull.Value;
            media.Value = (object?)session.Metrics?.Media.Ticks ?? DBNull.Value;
            estimated.Value = (object?)session.Metrics?.Estimated.Ticks ?? DBNull.Value;
            endedAt.Value = (object?)session.EndedAtUtc?.UtcTicks ?? DBNull.Value;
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
        if (hourlyUsage is { Count: > 0 })
        {
            SaveHourlyUsage(command, hourlyUsage);
        }
        if (focusSwitches is { Count: > 0 })
        {
            SaveFocusSwitches(command, focusSwitches);
        }
        if (segments is { Count: > 0 })
        {
            SaveSegments(command, segments);
        }
        transaction.Commit();
    }

    public void Dispose()
    {
        connection.Dispose();
        writerLock.Dispose();
    }
}

internal sealed record PeriodUsage(IReadOnlyList<ApplicationUsage> Applications, TimeSpan Estimated, bool HasIncompleteEstimates,
    int SessionCount = 0, TimeSpan? AverageSession = null);
internal sealed record ApplicationUsage(string Name, TimeSpan Open, TimeSpan? Estimated, TimeSpan? AverageSession = null);
internal readonly record struct ApplicationClassification(string? Category, string? ProductivityLabel, bool IsExcluded);
internal enum LimitScope { Application, Category }
internal readonly record struct ApplicationLimit(int DailyMinutes, int ExtraMinutes, bool IsPaused)
{
    public int EffectiveMinutes => Math.Min(SessionStore.MaximumDailyLimitMinutes, DailyMinutes + ExtraMinutes);
}
