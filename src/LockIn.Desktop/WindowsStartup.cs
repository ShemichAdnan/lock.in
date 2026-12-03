using System.IO;
using System.Runtime.InteropServices;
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
        string runtimeHost = Path.GetFullPath(Path.Combine(
            RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        if (assembly.Length > 0 && File.Exists(runtimeHost))
        {
            return $"\"{runtimeHost}\" \"{assembly}\" {StartInTrayArgument}";
        }

        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("The path to the current executable is unavailable.");
        return $"\"{executable}\" {StartInTrayArgument}";
    }
}
