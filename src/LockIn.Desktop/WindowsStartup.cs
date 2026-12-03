using System.IO;
using Microsoft.Win32;

namespace LockIn.Desktop;

internal sealed class WindowsStartup(string registryPath, Func<string> startupCommand)
{
    public const string StartInTrayArgument = "--start-in-tray";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LOCK.IN";
    private const int MaxCommandLength = 260;

    public static WindowsStartup ForCurrentUser() => new(RunKey, CreateStartupCommand);

    public bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(registryPath);
        return key?.GetValue(ValueName) is string;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            string command = startupCommand();
            if (command.Length > MaxCommandLength)
            {
                throw new InvalidOperationException("The path to LOCK.IN is too long for Windows startup.");
            }

            using RegistryKey key = Registry.CurrentUser.CreateSubKey(registryPath);
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        else
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(registryPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static string CreateStartupCommand()
    {
        string assembly = typeof(App).Assembly.Location;
        string? executable = assembly.Length == 0
            ? Environment.ProcessPath
            : Path.ChangeExtension(assembly, ".exe");
        if (executable is null || !File.Exists(executable))
        {
            throw new InvalidOperationException("The LOCK.IN executable is unavailable.");
        }

        return $"\"{executable}\" {StartInTrayArgument}";
    }
}
