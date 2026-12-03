using System.IO;
using System.Windows;
using LockIn.Desktop.Storage;
using Microsoft.Data.Sqlite;

namespace LockIn.Desktop;

public partial class App : Application
{
    private SessionStore? sessionStore;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string databasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LockIn", "activity.db");
        try
        {
            sessionStore = new(databasePath);
            MainWindow = new MainWindow(sessionStore);
            MainWindow.Show();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException)
        {
            MessageBox.Show($"Could not open local activity storage.\n\n{error.Message}",
                "LOCK.IN", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        sessionStore?.Dispose();
        base.OnExit(e);
    }
}
