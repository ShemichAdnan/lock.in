# LOCK.IN

LOCK.IN is a Windows desktop project for understanding how you spend time in different applications. It is built with C# and WPF.

## Current status

The desktop window shows the foreground process and its current session duration, refreshing about once a second. Switching processes completes one session and starts another. Tracking pauses after 60 seconds without keyboard or mouse input and starts a fresh session when input resumes. Completed sessions are shown for the current run.

## Run locally

On Windows with the .NET 10 SDK installed, run these commands from the repository root.

```powershell
dotnet build LockIn.sln
dotnet run --project src/LockIn.Desktop
```

To try the live preview, keep LOCK.IN visible next to another window and switch between them. Watch the current session timer and the completed sessions list.

To check idle detection, leave the computer untouched for one minute, then move the mouse. The current session display changes from paused to a new timer.

## First milestones

1. Measure time in the foreground application and account for idle time, screen lock, and sleep.
2. Store usage sessions in a local SQLite database and keep tracking when the dashboard is closed.
3. Show daily, weekly, and monthly usage, then add app categories and daily limits.

## Open apps and side-by-side windows

- Show open applications with user-facing windows, including apps in the background or minimized. Indicate which app currently has focus.
- Treat open state and measured time as separate information. If Visual Studio has focus while Chrome is visible beside it, the current tracker credits Visual Studio. Windows focus alone cannot tell which screen area someone is reading.
- Consider a manual activity choice for reading or watching an app without moving focus. Define how it should interact with idle detection and keep totals from counting the same seconds twice.

## Design goals

- Keep usage data on the device and support tracking offline as a standard Windows user.
- Record application identity and session times. Exclude keystrokes and screenshots from collection.
- Measure resource usage after background tracking is implemented. Initial targets are under 0.5% average CPU and under 50 MB of RAM for background tracking.
