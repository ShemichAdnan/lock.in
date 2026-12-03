# LOCK.IN

LOCK.IN is a Windows desktop project for understanding how you spend time in different applications. It is built with C# and WPF.

## Current status

The desktop window shows the Windows process name for the foreground application and refreshes about once a second. Usage duration and storage are planned for later milestones.

## Run locally

On Windows with the .NET 10 SDK installed, run these commands from the repository root.

```powershell
dotnet build LockIn.sln
dotnet run --project src/LockIn.Desktop
```

To try the live preview, keep LOCK.IN visible next to another window and click the other window. LOCK.IN updates to show the process that owns it.

## First milestones

1. Measure time in the foreground application and account for idle time, screen lock, and sleep.
2. Store usage sessions in a local SQLite database and keep tracking when the dashboard is closed.
3. Show daily, weekly, and monthly usage, then add app categories and daily limits.

## Design goals

- Keep usage data on the device and support tracking offline as a standard Windows user.
- Record application identity and session times. Exclude keystrokes and screenshots from collection.
- Measure resource usage after background tracking is implemented. Initial targets are under 0.5% average CPU and under 50 MB of RAM for background tracking.
