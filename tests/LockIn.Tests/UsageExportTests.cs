using LockIn.Desktop;

namespace LockIn.Tests;

public sealed class UsageExportTests
{
    [Fact]
    public void WritesAHeaderAndOneLinePerApplication()
    {
        MainWindow.UsageRow[] rows =
        [
            new("devenv", "Development", "Study", "02:10:00", "01:45:30", "00:35:10"),
            new("game", null, null, "00:40:00", "—", "—")
        ];

        string csv = MainWindow.BuildUsageCsv(rows, ",");

        Assert.Equal(
            "Application,Category,Productivity label,Open,Estimated,Average session\r\n" +
            "devenv,Development,Study,02:10:00,01:45:30,00:35:10\r\n" +
            "game,Uncategorized,,00:40:00,—,—\r\n", csv);
    }

    [Fact]
    public void QuotesSeparatorsAndQuotesAndKeepsFormulasAsText()
    {
        MainWindow.UsageRow[] rows = [new("editor", "Work; school", "Say \"hi\"", "00:01:00", "=1+1", "@SUM(A1)")];

        string csv = MainWindow.BuildUsageCsv(rows, ";");

        Assert.EndsWith("editor;\"Work; school\";\"Say \"\"hi\"\"\";00:01:00;'=1+1;'@SUM(A1)\r\n", csv);
    }

    [Theory]
    [InlineData("Day", "LOCK.IN daily 2026-12-18.csv")]
    [InlineData("Week", "LOCK.IN weekly 2026-12-18.csv")]
    [InlineData("Month", "LOCK.IN monthly 2026-12.csv")]
    public void SuggestsAFileNameForThePeriod(string periodName, string expected)
    {
        Assert.Equal(expected, MainWindow.UsageExportFileName(Enum.Parse<ReportPeriod>(periodName), new DateOnly(2026, 12, 18)));
    }
}
