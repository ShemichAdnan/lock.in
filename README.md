# LOCK.IN

LOCK.IN is a Windows desktop project for understanding how you spend time in different applications. It is built with C# and WPF.

## Current status

LOCK.IN measures how long each application has a desktop window open. Open windows count in parallel, including minimized and covered windows, and the clock keeps running without keyboard or mouse input. Multiple windows with the same process name share one timer. The foreground label is informational.

The window shows active timers and recent sessions. LOCK.IN saves active and completed sessions to a local SQLite database at approximately five-second intervals and when it closes. After a crash, the last successful save is available when LOCK.IN restarts.

## Run locally

On Windows with the .NET 10 SDK installed, run these commands from the repository root.

```powershell
dotnet build LockIn.sln
dotnet run --project src/LockIn.Desktop
```

To try the tracker, open two apps and minimize one. Both timers should keep running. Close a window and restart LOCK.IN to see its saved session in the recent list.

The database lives at `%LOCALAPPDATA%\LockIn\activity.db`. LOCK.IN samples windows about once a second while it is running, so very brief openings can fall between samples. The list is based on desktop windows, so a background service or a tray-only app without an open window is outside its scope.

## First milestones

1. Measure each open application's elapsed time and store its sessions in local SQLite.
2. Handle lock and sleep transitions and keep tracking when the dashboard is closed.
3. Show daily, weekly, and monthly usage, then add app categories and daily limits.

## Open apps and side-by-side windows

- If Visual Studio and Chrome are open side by side for one minute, each app records one minute. Report any future whole-computer total separately, because the same clock minute can belong to multiple apps.
- A video can play or a document can stay open while there is no input. Both count as open time.

## Design goals

- Keep usage data on the device and support tracking offline as a standard Windows user.
- Record application identity and session times. Exclude keystrokes and screenshots from collection.
- Measure resource usage after background tracking is implemented. Initial targets are under 0.5% average CPU and under 50 MB of RAM for background tracking.
