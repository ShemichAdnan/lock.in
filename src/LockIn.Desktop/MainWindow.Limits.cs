using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LockIn.Desktop.Storage;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class MainWindow
{
    private bool RefreshLimits()
    {
        try
        {
            Dictionary<string, int> limits = sessionStore.ReadApplicationLimits();
            LimitRow[] rows = ReadKnownApplications()
                .Concat(limits.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Select(name => new LimitRow(name, limits.TryGetValue(name, out int minutes) ? minutes : null))
                .ToArray();

            if (LimitApplications.ItemsSource is IEnumerable<LimitRow> current && current.SequenceEqual(rows))
            {
                return true;
            }

            var selection = LimitApplications.SelectedItem as LimitRow;
            string draft = DailyLimitMinutes.Text;
            LimitApplications.ItemsSource = rows;
            if (selection is not null)
            {
                LimitApplications.SelectedItem = rows.FirstOrDefault(row =>
                    StringComparer.OrdinalIgnoreCase.Equals(row.Application, selection.Application));
                if (LimitApplications.SelectedItem is not null)
                {
                    DailyLimitMinutes.Text = draft;
                }
            }
            if (rows.Length == 0)
            {
                LimitStatus.Text = "No tracked applications yet.";
            }
            return true;
        }
        catch (SqliteException)
        {
            LimitStatus.Text = "Could not load application limits.";
            return false;
        }
    }

    private void LimitApplicationChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = LimitApplications.SelectedItem as LimitRow;
        DailyLimitMinutes.IsEnabled = row is not null;
        SaveLimitButton.IsEnabled = row is not null;
        DailyLimitMinutes.Text = row?.DailyMinutes?.ToString(CultureInfo.CurrentCulture) ?? "";
        LimitStatus.Text = "";
    }

    private void SaveLimit(object sender, RoutedEventArgs e)
    {
        if (LimitApplications.SelectedItem is not LimitRow row)
        {
            return;
        }

        string text = DailyLimitMinutes.Text.Trim();
        int? minutes = null;
        if (text.Length > 0)
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out int value) ||
                value is < 1 or > SessionStore.MaximumDailyLimitMinutes)
            {
                LimitStatus.Text = "Enter a whole number from 1 to 1440.";
                return;
            }
            minutes = value;
        }

        try
        {
            sessionStore.SetApplicationLimit(row.Application, minutes);
            DailyLimitMinutes.Text = minutes?.ToString(CultureInfo.CurrentCulture) ?? "";
            if (RefreshLimits())
            {
                LimitStatus.Text = minutes is null ? "Daily limit removed." : "Daily limit saved.";
            }
        }
        catch (SqliteException)
        {
            LimitStatus.Text = "Could not save the daily limit.";
        }
    }

    private sealed record LimitRow(string Application, int? DailyMinutes);
}
