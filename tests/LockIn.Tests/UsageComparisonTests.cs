using LockIn.Desktop;
using LockIn.Desktop.Storage;

namespace LockIn.Tests;

public sealed class UsageComparisonTests
{
    [Theory]
    [InlineData(90, 60, "00:00:30 more so far")]
    [InlineData(30, 60, "00:00:30 less so far")]
    [InlineData(60, 60, "Same recorded time so far")]
    [InlineData(30, 0, "00:00:30 more so far")]
    public void ComparesRecordedEstimatesIncludingZero(int current, int previous, string expected)
    {
        string comparison = MainWindow.FormatUsageComparison(Usage(current), Usage(previous), inProgress: true);

        Assert.Equal($"{TimeSpan.FromSeconds(previous):hh\\:mm\\:ss} · {expected}", comparison);
    }

    [Fact]
    public void FinishedPeriodsAreNotMarkedSoFar()
    {
        Assert.Equal("00:01:00 · 00:00:30 more", MainWindow.FormatUsageComparison(Usage(90), Usage(60), inProgress: false));
    }

    [Fact]
    public void DistinguishesMissingEstimatesFromZero()
    {
        Assert.Equal("No recorded estimate", MainWindow.FormatUsageComparison(Usage(60), Usage(null), inProgress: true));
        Assert.Equal("00:01:00", MainWindow.FormatUsageComparison(Usage(null), Usage(60), inProgress: true));
    }

    [Fact]
    public void DescribesTheAverageSessionAndItsCount()
    {
        Assert.Equal("00:01:10 across 3 sessions",
            MainWindow.FormatAverageSession(Usage(60) with { SessionCount = 3, AverageSession = TimeSpan.FromSeconds(70) }));
        Assert.Equal("00:00:30 across 1 session",
            MainWindow.FormatAverageSession(Usage(60) with { SessionCount = 1, AverageSession = TimeSpan.FromSeconds(30) }));
        Assert.Equal("No sessions in this period yet", MainWindow.FormatAverageSession(Usage(null)));
    }

    private static PeriodUsage Usage(int? seconds)
    {
        TimeSpan? estimate = seconds is int value ? TimeSpan.FromSeconds(value) : null;
        return new([new("editor", TimeSpan.FromMinutes(2), estimate)], estimate.GetValueOrDefault(), estimate is null);
    }
}
