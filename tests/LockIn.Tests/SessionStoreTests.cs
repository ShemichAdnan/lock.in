using LockIn.Desktop.Storage;
using LockIn.Desktop.Tracking;
using Microsoft.Data.Sqlite;

namespace LockIn.Tests;

public sealed class SessionStoreTests : IDisposable
{
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), $"LockIn.Tests-{Guid.NewGuid():N}.db");
    private static readonly DateTimeOffset Start = new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SavingTheSameSessionAndRunUpdatesTotalsWithoutDuplicates()
    {
        var run = Guid.NewGuid();
        var initial = Session("editor", Start, 2);
        var updated = Session("editor", Start, 5) with { Id = initial.Id };
        using (var store = new SessionStore(databasePath))
        {
            store.Save([initial], run, TimeSpan.FromSeconds(1));
            store.Save([updated], run, TimeSpan.FromSeconds(3));
        }

        using var reopened = new SessionStore(databasePath);
        Assert.Equal(updated, Assert.Single(reopened.ReadRecent(10)));
        Assert.Equal((TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(3)), reopened.ReadTotals());
    }

    [Fact]
    public void ReportsCountOnlyTheSelectedPeriodAndGroupProcessNamesIgnoringCase()
    {
        using var store = new SessionStore(databasePath);
        store.Save([
            Session("editor", Start, 2),
            Session("Editor", Start.AddMinutes(1), 4),
            Session("browser", Start.AddDays(1), 7)
        ], Guid.NewGuid(), TimeSpan.Zero);

        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        PeriodUsage today = store.ReadUsage(day, day.AddDays(1), TimeZoneInfo.Utc);
        PeriodUsage twoDays = store.ReadUsage(day, day.AddDays(2), TimeZoneInfo.Utc);

        ApplicationUsage editor = Assert.Single(today.Applications);
        Assert.Equal(TimeSpan.FromSeconds(6), editor.Open);
        Assert.Equal(TimeSpan.FromSeconds(6), editor.Estimated);
        Assert.Equal(TimeSpan.FromSeconds(6), today.Estimated);
        Assert.False(today.HasIncompleteEstimates);
        Assert.Equal(2, twoDays.Applications.Count);
        Assert.Equal(TimeSpan.FromSeconds(13), twoDays.Estimated);
    }

    [Fact]
    public void OlderDatabaseKeepsOpenTimeWithoutInventingAnEstimate()
    {
        using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE ApplicationSessions (
                    Id TEXT PRIMARY KEY, ProcessName TEXT NOT NULL,
                    StartedAtUtcTicks INTEGER NOT NULL, DurationTicks INTEGER NOT NULL
                );
                INSERT INTO ApplicationSessions VALUES ($id, 'editor', $start, $duration);
                """;
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
            command.Parameters.AddWithValue("$start", Start.UtcTicks);
            command.Parameters.AddWithValue("$duration", TimeSpan.FromSeconds(4).Ticks);
            command.ExecuteNonQuery();
        }

        using var store = new SessionStore(databasePath);
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        PeriodUsage usage = store.ReadUsage(day, day.AddDays(1), TimeZoneInfo.Utc);
        ApplicationUsage application = Assert.Single(usage.Applications);

        Assert.Equal(TimeSpan.FromSeconds(4), application.Open);
        Assert.Null(application.Estimated);
        Assert.Equal(TimeSpan.Zero, usage.Estimated);
        Assert.True(usage.HasIncompleteEstimates);
    }

    [Fact]
    public void ExclusionPersistsAndCanBeClearedWithoutLosingClassificationOrHistory()
    {
        using (var store = new SessionStore(databasePath))
        {
            store.Save([Session("editor", Start, 2)], Guid.NewGuid(), TimeSpan.Zero);
            store.SetApplicationClassification("editor", "Development", "Study", isExcluded: true);
        }

        using var reopened = new SessionStore(databasePath);
        Assert.Equal(new ApplicationClassification("Development", "Study", true),
            reopened.ReadApplicationClassifications()["EDITOR"]);
        reopened.SetApplicationClassification("EDITOR", "Development", "Study", isExcluded: false);
        Assert.Equal(new ApplicationClassification("Development", "Study", false),
            reopened.ReadApplicationClassifications()["editor"]);
        Assert.Single(reopened.ReadRecent(10));
    }

    [Fact]
    public void DailyLimitPersistsAndCanBeUpdatedOrRemoved()
    {
        using (var store = new SessionStore(databasePath))
        {
            Assert.Empty(store.ReadApplicationLimits());
            store.SetApplicationLimit("editor", 30);
        }

        using var reopened = new SessionStore(databasePath);
        Assert.Equal(30, reopened.ReadApplicationLimits()["EDITOR"]);
        reopened.SetApplicationLimit("Editor", 60);
        Assert.Equal(60, Assert.Single(reopened.ReadApplicationLimits()).Value);
        reopened.SetApplicationLimit("editor", null);
        Assert.Empty(reopened.ReadApplicationLimits());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1441)]
    public void InvalidDailyLimitLeavesSavedValueIntact(int minutes)
    {
        using var store = new SessionStore(databasePath);
        store.SetApplicationLimit("editor", 1440);

        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetApplicationLimit("editor", minutes));
        Assert.Equal(1440, store.ReadApplicationLimits()["editor"]);
    }

    public void Dispose()
    {
        File.Delete(databasePath);
        File.Delete(databasePath + ".lock");
    }

    private static ApplicationSession Session(string process, DateTimeOffset start, int seconds)
    {
        TimeSpan duration = TimeSpan.FromSeconds(seconds);
        return new(Guid.NewGuid(), process, start, duration, new SessionMetrics(duration, TimeSpan.Zero, duration),
            start + duration);
    }
}
