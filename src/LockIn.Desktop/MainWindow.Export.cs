using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private static readonly string[] CsvHeader =
        ["Application", "Category", "Productivity label", "Open", "Estimated", "Average session"];

    internal static string BuildUsageCsv(IEnumerable<UsageRow> rows, string separator)
    {
        var csv = new StringBuilder();
        AppendCsvLine(csv, CsvHeader, separator);
        foreach (UsageRow row in rows)
        {
            AppendCsvLine(csv, [row.Application, row.Category ?? "Uncategorized", row.ProductivityLabel ?? "",
                row.Open, row.Estimated, row.AverageSession], separator);
        }
        return csv.ToString();
    }

    private static void AppendCsvLine(StringBuilder csv, IEnumerable<string> fields, string separator)
    {
        csv.AppendJoin(separator, fields.Select(field => QuoteCsvField(field, separator)));
        csv.Append("\r\n");
    }

    private static string QuoteCsvField(string field, string separator)
    {
        // Spreadsheet apps treat a leading =, +, - or @ as a formula, so typed names are kept as plain text.
        if (field.Length > 0 && "=+-@".Contains(field[0]))
        {
            field = "'" + field;
        }

        bool needsQuotes = field.Contains(separator) || field.Contains('"') || field.Contains('\n') || field.Contains('\r');
        return needsQuotes ? $"\"{field.Replace("\"", "\"\"")}\"" : field;
    }

    internal static string UsageExportFileName(ReportPeriod period, DateOnly firstDay) => period switch
    {
        ReportPeriod.Week => $"LOCK.IN weekly {firstDay:yyyy-MM-dd}.csv",
        ReportPeriod.Month => $"LOCK.IN monthly {firstDay:yyyy-MM}.csv",
        _ => $"LOCK.IN daily {firstDay:yyyy-MM-dd}.csv"
    };

    private void ExportUsageCsv(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UsageReport report || report.VisibleApplications.Count == 0)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export report as CSV",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = UsageExportFileName(report.Period, report.DisplayedStart)
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        IReadOnlyList<UsageRow> rows = report.VisibleApplications;
        try
        {
            File.WriteAllText(dialog.FileName, BuildUsageCsv(rows, CultureInfo.CurrentCulture.TextInfo.ListSeparator),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            report.ExportStatus = $"Exported {rows.Count:N0} {(rows.Count == 1 ? "application" : "applications")} to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            report.ExportStatus = $"Could not save the CSV file. {error.Message}";
        }
    }
}
