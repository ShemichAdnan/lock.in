using LockIn.Desktop;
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
    public void AverageSessionCountsOnlySessionsInsideThePeriod()
    {
        using var store = new SessionStore(databasePath);
        store.Save([
            Session("editor", Start, 60),
            Session("Editor", Start.AddMinutes(5), 120),
            Session("browser", Start.AddMinutes(10), 30),
            Session("editor", new DateTimeOffset(2026, 1, 10, 23, 50, 0, TimeSpan.Zero), 1200)
        ], Guid.NewGuid(), TimeSpan.Zero);

        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        PeriodUsage usage = store.ReadUsage(day, day.AddDays(1), TimeZoneInfo.Utc);

        Assert.Equal(3, usage.SessionCount);
        Assert.Equal(TimeSpan.FromSeconds(70), usage.AverageSession);
        Assert.Equal(TimeSpan.FromSeconds(90), usage.Applications.Single(app => app.Name == "editor").AverageSession);
        Assert.Equal(TimeSpan.FromSeconds(30), usage.Applications.Single(app => app.Name == "browser").AverageSession);

        PeriodUsage nextDay = store.ReadUsage(day.AddDays(1), day.AddDays(2), TimeZoneInfo.Utc);
        Assert.Equal(0, nextDay.SessionCount);
        Assert.Null(nextDay.AverageSession);
        Assert.Null(Assert.Single(nextDay.Applications).AverageSession);
    }

    [Fact]
    public void TimelineSegmentsAreUpdatedInPlaceAndReadForOneLocalDay()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test UTC+1", TimeSpan.FromHours(1), "Test UTC+1", "Test UTC+1");
        var segment = new ActivitySegment(Guid.NewGuid(), "editor", Start, Start.AddMinutes(2));
        var lateEvening = new ActivitySegment(Guid.NewGuid(), "browser",
            new DateTimeOffset(2026, 1, 10, 23, 30, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 10, 23, 40, 0, TimeSpan.Zero));
        using (var store = new SessionStore(databasePath))
        {
            store.Save([], Guid.NewGuid(), TimeSpan.Zero, segments: [segment, lateEvening]);
            store.Save([], Guid.NewGuid(), TimeSpan.Zero, segments: [segment with { EndedAt = Start.AddMinutes(5) }]);
        }

        using var reopened = new SessionStore(databasePath);
        var day = new DateOnly(2026, 1, 10);
        Assert.Equal([segment with { EndedAt = Start.AddMinutes(5) }], reopened.ReadTimeline(day, zone));
        Assert.Equal([lateEvening], reopened.ReadTimeline(day.AddDays(1), zone));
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
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        using (var store = new SessionStore(databasePath))
        {
            Assert.Empty(store.ReadApplicationLimits(day));
            store.SetApplicationLimit("editor", 30);
        }

        using var reopened = new SessionStore(databasePath);
        Assert.Equal(30, reopened.ReadApplicationLimits(day)["EDITOR"].DailyMinutes);
        reopened.SetApplicationLimit("Editor", 60);
        Assert.Equal(60, Assert.Single(reopened.ReadApplicationLimits(day)).Value.DailyMinutes);
        reopened.SetApplicationLimit("editor", null);
        Assert.Empty(reopened.ReadApplicationLimits(day));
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
        Assert.Equal(1440, store.ReadApplicationLimits(DateOnly.FromDateTime(Start.UtcDateTime))["editor"].DailyMinutes);
    }

    [Fact]
    public void DailyOverridesSurviveRestartAndExpireOnTheNextLocalDay()
    {
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        using (var store = new SessionStore(databasePath))
        {
            store.SetApplicationLimit("editor", 60);
            store.SetApplicationLimitOverride("EDITOR", day, 15, isPaused: true);
        }

        using var reopened = new SessionStore(databasePath);
        Assert.Equal(new ApplicationLimit(60, 15, true), reopened.ReadApplicationLimits(day)["editor"]);
        Assert.Equal(new ApplicationLimit(60, 0, false), reopened.ReadApplicationLimits(day.AddDays(1))["editor"]);
        reopened.SetApplicationLimitOverride("editor", day, 15, isPaused: false);
        Assert.Equal(75, reopened.ReadApplicationLimits(day)["editor"].EffectiveMinutes);
        Assert.False(reopened.ReadApplicationLimits(day)["editor"].IsPaused);

        reopened.SetApplicationLimit("editor", null);
        reopened.SetApplicationLimit("editor", 20);
        Assert.Equal(new ApplicationLimit(20, 0, false), reopened.ReadApplicationLimits(day)["editor"]);
    }

    [Fact]
    public void EditingTheBaseLimitKeepsTodaysExtensionWithinTheMaximum()
    {
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        using var store = new SessionStore(databasePath);
        store.SetApplicationLimit("editor", 60);
        store.SetApplicationLimitOverride("editor", day, 15, isPaused: false);
        store.SetApplicationLimit("editor", 1435);

        Assert.Equal(1440, store.ReadApplicationLimits(day)["editor"].EffectiveMinutes);
        Assert.Equal(1435, store.ReadApplicationLimits(day.AddDays(1))["editor"].EffectiveMinutes);
    }

    [Fact]
    public void DailyLimitProgressUsesEstimatesFromTheCurrentLocalDay()
    {
        using var store = new SessionStore(databasePath);
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test UTC+1", TimeSpan.FromHours(1), "Test UTC+1", "Test UTC+1");
        var midnight = new DateTimeOffset(2026, 1, 10, 23, 0, 0, TimeSpan.Zero);
        var previous = Session("editor", midnight.AddMinutes(-30), 1200);
        var current = Session("Editor", midnight, 600) with
        {
            Metrics = new SessionMetrics(TimeSpan.FromMinutes(3), TimeSpan.Zero, TimeSpan.FromMinutes(2))
        };
        var legacy = Session("editor", midnight.AddMinutes(15), 600) with { Metrics = null };
        store.Save([previous, current, legacy], Guid.NewGuid(), TimeSpan.Zero);

        var day = new DateOnly(2026, 1, 11);
        ApplicationUsage usage = Assert.Single(store.ReadUsage(day, day.AddDays(1), zone).Applications);
        Assert.Equal(TimeSpan.FromMinutes(20), usage.Open);
        var progress = new DailyLimitProgress(TimeSpan.FromMinutes(10), usage.Estimated.GetValueOrDefault());
        Assert.Equal(TimeSpan.FromMinutes(2), progress.Used);
        Assert.Equal(TimeSpan.FromMinutes(8), progress.Remaining);
        Assert.Equal(20, progress.Percent);
    }

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(10, 0, 100)]
    [InlineData(15, 0, 100)]
    public void DailyLimitProgressStaysWithinItsDisplayRange(int usedMinutes, int remainingMinutes, int percent)
    {
        var progress = new DailyLimitProgress(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(usedMinutes));

        Assert.Equal(TimeSpan.FromMinutes(remainingMinutes), progress.Remaining);
        Assert.Equal(percent, progress.Percent);
    }

    [Fact]
    public void LimitAlertsAreRecordedOncePerLevelAndLocalDayAcrossReopens()
    {
        var day = new DateOnly(2026, 1, 11);
        using (var store = new SessionStore(databasePath))
        {
            Assert.False(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.None));
            Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Warning));
        }

        using var reopened = new SessionStore(databasePath);
        Assert.False(reopened.RecordDailyLimitAlert("EDITOR", day, DailyLimitAlertLevel.Warning));
        Assert.True(reopened.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
        Assert.False(reopened.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
        Assert.False(reopened.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Warning));
        Assert.True(reopened.RecordDailyLimitAlert("editor", day.AddDays(1), DailyLimitAlertLevel.Reached));
        Assert.False(reopened.RecordDailyLimitAlert("editor", day.AddDays(1), DailyLimitAlertLevel.Warning));
        Assert.True(reopened.RecordDailyLimitAlert("browser", day, DailyLimitAlertLevel.Warning));
    }

    [Fact]
    public void ChangingTheLimitRearmsBothAlertsButPausingAndSavingTheSameValueDoNot()
    {
        using var store = new SessionStore(databasePath);
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        store.SetApplicationLimit("editor", 60);
        Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
        store.SetApplicationLimit("editor", 60);
        store.SetApplicationLimitOverride("editor", day, 0, isPaused: true);
        store.SetApplicationLimitOverride("editor", day, 0, isPaused: false);
        Assert.False(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));

        store.SetApplicationLimitOverride("editor", day, 15, isPaused: false);
        Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Warning));
        Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
        store.SetApplicationLimit("editor", 80);
        Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Warning));
        Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
    }

    [Fact]
    public void QuickExtensionCanBeUsedOncePerAppPerDayAndRearmsAlerts()
    {
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        using (var store = new SessionStore(databasePath))
        {
            store.SetApplicationLimit("editor", 60);
            Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Warning));
            Assert.False(store.TryQuickExtendLimit("editor", day, 60));
            Assert.True(store.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
            Assert.False(store.TryQuickExtendLimit("editor", day, 59));
            Assert.True(store.TryQuickExtendLimit("EDITOR", day, 60));
            Assert.Equal(75, store.ReadApplicationLimits(day)["editor"].EffectiveMinutes);
        }

        using var reopened = new SessionStore(databasePath);
        Assert.True(reopened.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Warning));
        Assert.True(reopened.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
        Assert.False(reopened.TryQuickExtendLimit("editor", day, 75));
        reopened.SetApplicationLimit("editor", null);
        reopened.SetApplicationLimit("editor", 60);
        Assert.True(reopened.RecordDailyLimitAlert("editor", day, DailyLimitAlertLevel.Reached));
        Assert.False(reopened.TryQuickExtendLimit("editor", day, 60));
        Assert.True(reopened.RecordDailyLimitAlert("editor", day.AddDays(1), DailyLimitAlertLevel.Reached));
        Assert.True(reopened.TryQuickExtendLimit("editor", day.AddDays(1), 60));
    }

    [Theory]
    [InlineData(60, 3299, "None")]
    [InlineData(60, 3300, "Warning")]
    [InlineData(60, 3600, "Reached")]
    [InlineData(60, 3700, "Reached")]
    [InlineData(1, 47, "None")]
    [InlineData(1, 48, "Warning")]
    public void DailyLimitAlertUsesTheSmallerOfFiveMinutesAndOneFifthOfTheLimit(
        int limitMinutes, int usedSeconds, string expected)
    {
        var progress = new DailyLimitProgress(TimeSpan.FromMinutes(limitMinutes), TimeSpan.FromSeconds(usedSeconds));
        Assert.Equal(expected, progress.AlertLevel.ToString());
    }

    [Fact]
    public void CategoryBudgetCombinesEstimatedTimeForAppsUsingTheirCurrentCategory()
    {
        using var store = new SessionStore(databasePath);
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        store.Save([
            Session("game1", Start, 2100),
            Session("game2", Start.AddHours(1), 1500),
            Session("editor", Start.AddHours(2), 300),
            Session("game2", Start.AddDays(-1), 600),
            Session("game1", Start.AddHours(3), 600) with { Metrics = null }
        ], Guid.NewGuid(), TimeSpan.Zero);
        store.SetApplicationClassification("game1", "Gaming", "", false);
        store.SetApplicationClassification("game2", "gaming", "", false);
        PeriodUsage usage = store.ReadUsage(day, day.AddDays(1), TimeZoneInfo.Utc);

        var totals = MainWindow.GetCategoryUsage(usage.Applications, store.ReadApplicationClassifications());
        Assert.Equal(TimeSpan.FromHours(1), Assert.Single(totals).Value);
        Assert.Equal(DailyLimitAlertLevel.Reached, new DailyLimitProgress(TimeSpan.FromHours(1), totals["GAMING"]).AlertLevel);

        store.SetApplicationClassification("game2", "Other", "", false);
        totals = MainWindow.GetCategoryUsage(usage.Applications, store.ReadApplicationClassifications());
        Assert.Equal(TimeSpan.FromMinutes(35), totals["Gaming"]);
        Assert.Equal(TimeSpan.FromMinutes(25), totals["Other"]);
    }

    [Fact]
    public void CategoryLimitsAndAlertsRemainIndependentFromAppsWithTheSameName()
    {
        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        using (var store = new SessionStore(databasePath))
        {
            store.SetApplicationLimit("Gaming", 30);
            store.SetApplicationLimit("Gaming", 60, LimitScope.Category);
            Assert.True(store.RecordDailyLimitAlert("Gaming", day, DailyLimitAlertLevel.Reached));
            Assert.True(store.RecordDailyLimitAlert("gaming", day, DailyLimitAlertLevel.Reached, LimitScope.Category));
            Assert.True(store.TryQuickExtendLimit("GAMING", day, 60, LimitScope.Category));
        }

        using var reopened = new SessionStore(databasePath);
        Assert.Equal(75, reopened.ReadApplicationLimits(day, LimitScope.Category)["gaming"].EffectiveMinutes);
        Assert.True(reopened.RecordDailyLimitAlert("Gaming", day, DailyLimitAlertLevel.Warning, LimitScope.Category));
        Assert.True(reopened.RecordDailyLimitAlert("Gaming", day, DailyLimitAlertLevel.Reached, LimitScope.Category));
        Assert.False(reopened.TryQuickExtendLimit("Gaming", day, 75, LimitScope.Category));
        Assert.True(reopened.TryQuickExtendLimit("gaming", day, 30));
        reopened.SetApplicationLimitOverride("gaming", day, 15, true, LimitScope.Category);
        Assert.True(reopened.ReadApplicationLimits(day, LimitScope.Category)["gaming"].IsPaused);
        Assert.Equal(new ApplicationLimit(60, 0, false), reopened.ReadApplicationLimits(day.AddDays(1), LimitScope.Category)["gaming"]);
        reopened.SetApplicationLimit("gaming", null, LimitScope.Category);
        Assert.Empty(reopened.ReadApplicationLimits(day, LimitScope.Category));
        Assert.Equal(45, reopened.ReadApplicationLimits(day)["gaming"].EffectiveMinutes);
    }

    [Fact]
    public void FocusHistoryPersistsWithoutDuplicatesAndSummarizesAllSavedSessions()
    {
        TimeSpan planned = TimeSpan.FromMinutes(25);
        var completed = new FocusSessionResult(Guid.NewGuid(), Start, planned, planned, true);
        var stopped = new FocusSessionResult(Guid.NewGuid(), Start.AddHours(1), planned, TimeSpan.FromMinutes(8), false);
        using (var store = new SessionStore(databasePath))
        {
            Assert.Empty(store.ReadFocusHistory(50).Sessions);
            store.SaveFocusSession(completed);
            store.SaveFocusSession(completed);
            store.SaveFocusSession(stopped);
        }

        using var reopened = new SessionStore(databasePath);
        FocusHistory history = reopened.ReadFocusHistory(1);
        Assert.Equal(2, history.Total);
        Assert.Equal(1, history.Completed);
        Assert.Equal(planned, history.CompletedTime);
        Assert.Equal(stopped, Assert.Single(history.Sessions));
        Assert.Equal(completed, reopened.ReadFocusHistory(50).Sessions[1]);
    }

    [Fact]
    public void FocusTotalsCountOnlySessionsStartedInThePeriod()
    {
        TimeSpan planned = TimeSpan.FromMinutes(25);
        using var store = new SessionStore(databasePath);
        store.SaveFocusSession(new(Guid.NewGuid(), Start, planned, planned, true));
        store.SaveFocusSession(new(Guid.NewGuid(), Start.AddHours(2), planned, TimeSpan.FromMinutes(5), false));
        store.SaveFocusSession(new(Guid.NewGuid(), Start.AddDays(1), planned, planned, true));

        var day = DateOnly.FromDateTime(Start.UtcDateTime);
        Assert.Equal((2L, 1L), store.ReadFocusTotals(day, day.AddDays(1), TimeZoneInfo.Utc));
        Assert.Equal((0L, 0L), store.ReadFocusTotals(day.AddDays(2), day.AddDays(3), TimeZoneInfo.Utc));
    }

    [Fact]
    public void PeakHourCombinesCheckpointsAndMatchingHoursAcrossDays()
    {
        var day = new DateOnly(2026, 1, 10);
        var run = Guid.NewGuid();
        using var store = new SessionStore(databasePath);
        Assert.Null(store.ReadPeakHour(day, day.AddDays(2)));

        store.Save([], run, TimeSpan.Zero, new Dictionary<(DateOnly, int), TimeSpan>
        {
            [(day, 9)] = TimeSpan.FromMinutes(10),
            [(day, 18)] = TimeSpan.FromMinutes(30)
        });
        store.Save([], run, TimeSpan.Zero, new Dictionary<(DateOnly, int), TimeSpan>
        {
            [(day, 9)] = TimeSpan.FromMinutes(5),
            [(day.AddDays(1), 9)] = TimeSpan.FromMinutes(25),
            [(day.AddDays(2), 6)] = TimeSpan.FromHours(1)
        });

        Assert.Equal((18, TimeSpan.FromMinutes(30)), store.ReadPeakHour(day, day.AddDays(1)));
        Assert.Equal((9, TimeSpan.FromMinutes(40)), store.ReadPeakHour(day, day.AddDays(2)));
    }

    [Fact]
    public void FocusSwitchReportSumsCheckpointsAndDistinguishesMissingDataFromZero()
    {
        var day = new DateOnly(2026, 1, 10);
        var run = Guid.NewGuid();
        using var store = new SessionStore(databasePath);
        Assert.Null(store.ReadFocusSwitches(day, day.AddDays(1)));

        store.Save([], run, TimeSpan.Zero, focusSwitches: new Dictionary<DateOnly, int>
        {
            [day] = 0,
            [day.AddDays(1)] = 5
        });
        store.Save([], run, TimeSpan.Zero, focusSwitches: new Dictionary<DateOnly, int>
        {
            [day.AddDays(1)] = 3,
            [day.AddDays(2)] = 2
        });

        Assert.Equal(0L, store.ReadFocusSwitches(day, day.AddDays(1)));
        Assert.Equal(8L, store.ReadFocusSwitches(day, day.AddDays(2)));
        Assert.Equal(10L, store.ReadFocusSwitches(day, day.AddDays(3)));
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
