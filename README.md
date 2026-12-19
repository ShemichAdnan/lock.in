# LOCK.IN

LOCK.IN is a Windows desktop project for understanding how you spend time in different applications. It is built with C# and WPF.

## Current status

LOCK.IN tracks several activity metrics. Multiple windows with the same process name share one session.

| Metric | Meaning |
| --- | --- |
| Open | Time with a desktop window open, including minimized or covered windows. |
| Focus | Part of open time for which Windows reports the process in the foreground. |
| Background | Open time minus focus time. |
| Media | Time Windows reports a matching media session as playing. |
| Estimated | Time allocated to this application by the activity rules below. |
| Time without input | Computer-wide time beyond two minutes without keyboard or mouse input. This can overlap with playback. |

Total estimated use credits at most one app per second. Open and media time can overlap across apps. Active and completed sessions are saved to local SQLite about every five seconds and on exit. Earlier records keep their open time. Their additional metrics are unknown and excluded from the estimated total.

Closing the dashboard with **X** hides it in the Windows notification area while tracking continues. Double-click the **LOCK.IN** tray icon or right-click it and select **Open LOCK.IN** to reopen the dashboard. Select **Exit** in the tray menu to save the remaining activity and quit. Windows may put the icon in the hidden icons menu next to the clock.

The dashboard refreshes its tables only while visible and not minimized. Sampling and SQLite checkpoints continue in the background, and reopening the dashboard shows the latest activity.

The **Daily**, **Weekly**, and **Monthly** tabs group saved open and estimated time by application. Reports use the local time zone, with weeks starting on Monday and months starting on the first calendar day. Each report opens on the current period, marked as so far. Use **Previous** and **Next** to view earlier periods, and **Today**, **This week**, or **This month** to return. Each tab remembers its period while LOCK.IN is running. A report for the current period refreshes after SQLite checkpoints. New sessions split at local midnight. Older sessions that cross a report boundary contribute their overlapping open time. Their estimated time is excluded when it cannot be assigned to the selected period.

A summary above the application table describes the selected period. **Previous day**, **Previous week**, or **Previous month** compares the total with the full calendar period before it, and shows a difference when both periods have recorded estimates. The summary also lists the top three apps, the top category and focus sessions started in the period. Weekly and monthly reports add active days, the daily average on those days and the busiest day. A period without recorded estimates shows no summary.

**Insights** below the summary are suggestions built from simple rules on the recorded data, with at most five per period:

- A stretch of 2 hours or more of recorded use without a 5-minute break, from the timeline.
- At least 30 minutes of use between midnight and 5:00.
- App switches more often than every 3 minutes of use, after at least an hour of use, with the hour that had the most switches.
- The category with the largest rise from the previous period, at least 30 minutes and 25%. In a period still in progress, a rise is shown only once it already exceeds the whole previous period.
- The category with the largest fall, with the same limits, for finished periods only.
- All focus sessions completed, or fewer than half completed, once at least three were started in the period.

The insights use data that LOCK.IN collects only from the versions that added the timeline, hourly totals and app switches.

**Most active hour** shows the local hour with the most recorded **Estimated** time. The weekly and monthly reports combine matching hours across days. Hourly totals start with this version. Each tracking sample is assigned to the local hour in which it began.

**App switches** counts changes between different tracked apps in consecutive foreground samples. The count starts with this version and belongs to the local day of the new foreground sample.

**Average session** divides the open time of sessions that started and ended within the period by their number. The **Avg. session** column shows the same average for each application. A session ends when the app's last window closes, at local midnight, or when tracking pauses for lock, sleep, or a manual pause. A session still in progress counts with its time so far. Older sessions that cross a report boundary are left out of the average.

The **Timeline** tab lists when each application received **Estimated** time on the selected day, with start, end, category, and duration. A new entry starts when the credited app changes, after time without credited use, or at local midnight. Entries shorter than one minute are hidden by default, while the summary still counts them. The timeline starts with this version and is saved with the other activity about every five seconds.

**Estimated use by category** adds up the same estimates using each app's current category. Apps without a category appear under **Uncategorized**. A dash means the category has no recorded estimate for that period.

Use **Search applications** and **Filter by category** in a report to narrow the application rows. The period total and category summary show the whole period. Each report remembers its filters while LOCK.IN is running.

**Export CSV** saves the application rows currently shown in a report, after search and filter, with their category, productivity label, open, estimated and average session time. Durations use the `hh:mm:ss` format. The file is UTF-8 and uses the list separator of the Windows region settings, so spreadsheet apps on the same computer open it in columns. Values that start with `=`, `+`, `-` or `@` get a leading apostrophe, so they are not run as formulas.

In **Categories**, select a tracked application and choose **Development**, **Gaming**, **Communication**, **Browsing**, or **Other**, or type a custom category. You can also give the app a productivity label such as `Study` or `Break`. Leave either field blank to clear it. Reports display the app's current category and label alongside past and present usage. You can search for applications by name, filter by category, and click a column header to sort the list.

To stop recording new activity for an app, select it in **Categories**, check **Exclude from tracking**, and select **Save changes**. Its previously recorded sessions stay in the reports. To resume recording, clear the checkbox and save again. The setting applies to all windows with the same process name.

In **Categories**, choose **Excluded from tracking** from **Filter by category or tracking status** to find excluded apps.

In **App Limits**, select a tracked app, enter a daily limit from 1 to 1440 minutes, and choose **Save limit**. Save an empty field to remove the limit. Progress uses today's recorded **Estimated** time and refreshes after activity is saved. Earlier records without an estimate do not contribute to limit usage.

**Add 15 min today** raises today's limit by up to 15 minutes, capped at 1440 minutes. **Pause for today** silences limit notifications while usage continues to count. **Resume limit** uses all of today's recorded usage, including any time during the pause. At local midnight, the extension and pause expire and the saved daily limit applies to the new day.

LOCK.IN shows reminders when an app is close to its limit and when it reaches it, even with the dashboard hidden. The warning starts at five minutes remaining or 20% of the limit remaining, whichever is smaller. Each stage is sent once until the limit changes or a new local day begins. If today's usage already meets the new limit, the next check sends the reached reminder.

When an app or category reaches its limit, a LOCK.IN desktop popup offers **+15 min** if the full extension fits within the daily maximum and the shortcut is still available. You can use this shortcut once per app or category per local day, including across restarts. Further reminders use the Windows notification area. Manual changes in **App Limits** remain available.

In **App Limits**, check **Show category limits** to set a shared daily limit for a default or custom category. The budget adds up today's **Estimated** time for apps currently assigned to that category. For example, two games with 35 and 25 minutes of estimated use reach a 60-minute Gaming limit. The same time also contributes to any individual app limit. Reassigning an app moves its recorded usage to the new category. Category limits support the same reminders, pause and extension as app limits.

Choose **Pause tracking** in the tray menu to save the current sessions and stop all counters. **Resume tracking** starts fresh sessions when Windows is awake and unlocked. A manual pause stays active through lock, sleep, and wake during the current run.

Select **Start with Windows** in the tray menu to opt in to starting LOCK.IN in the notification area after signing in. The setting applies to the current Windows account. If you move the executable, toggle the option off and back on from its new location.

The default build includes the .NET Desktop Runtime and places `LockIn.Desktop.exe` and its dependencies under the Windows architecture folder, such as `win-x64`. Keep those files together when launching the executable directly. Windows startup launches that graphical executable.

LOCK.IN also saves and ends the current sessions when Windows locks or prepares to sleep. All counters pause until Windows is awake and unlocked. The next observation begins new sessions, so the locked or sleeping interval does not get added to the totals.

In the **Focus** tab, choose a session length and a reminder mode before starting. **Remind me about selected apps** sends a tray reminder when you switch to a selected app. **Remind me outside selected apps or categories** sends a reminder when you switch to a tracked app outside your choices. You can allow whole categories and individual apps in the same session. **Timer only** runs the countdown on its own.

The **History** panel next to the timer shows the latest 50 sessions, their planned and elapsed time, and whether they were completed or ended early. The summary includes all saved sessions. Paused time is excluded from elapsed time. Sessions are saved when they finish, when you end them, or when you exit LOCK.IN normally.

## Run locally

On Windows 10 version 2004 or later with the .NET 10 SDK installed, run these commands from the repository root.

```powershell
dotnet build LockIn.sln
dotnet run --project src/LockIn.Desktop
```

To try the tracker, open two apps and switch focus between them. Open time grows for both, while focus and estimated time can differ. Close one of the tracked apps to see its completed session in the recent list.

To check the pause, lock Windows with `Win+L` and unlock it after a short wait. The earlier sessions should appear in the recent list, and the open app counters should start fresh.

The database lives at `%LOCALAPPDATA%\LockIn\activity.db`. LOCK.IN samples windows about once a second while it is running, so very brief openings can fall between samples. The list is based on desktop windows, so a background service or a tray-only app without an open window is outside its scope.

## Automated tests

Run the xUnit tests from the repository root on Windows with the .NET 10 SDK.

```powershell
dotnet test LockIn.sln
```

The tracking tests simulate time, focus and media signals. The SQLite tests create a temporary database per test and remove it afterwards.

GitHub Actions builds the solution in Release mode and runs the same tests on Windows on pushes to `main` and pull requests targeting `main`. See the **Actions** tab for results.

## First milestones

1. Track focus, open time, and playback, and store estimated use in local SQLite.
2. Handle lock and sleep transitions and keep tracking from the Windows notification area when the dashboard is closed.
3. Show daily, weekly, and monthly usage, then add app categories and daily limits.

## Future ideas


- Consider an optional PIN for pausing or exiting on a shared computer. Review how to explain tracking to everyone who uses the device and what the Windows account permissions can enforce before designing the feature.

## Estimating use

- Recent input favors the focused app. That app gets up to two minutes of estimated time after the last input, or continues to receive credit when it is itself reporting playback.
- After 15 seconds without input, a single plausible playback window can take priority. This includes Windows-reported video with a non-minimized window, or playback in a sufficiently large non-minimized Chromium browser window. Window size is a hint because Chromium can report video as music and Windows cannot tell which window the user is watching.
- Background music is still recorded as media time while another app is actively used. If several playback apps are plausible, the engine falls back to the focused app and input rules.
- Media detection depends on apps exposing a Windows media session with a recognizable app identity. Voice calls and unreported or unmatched playback can be absent. Reading without input eventually becomes ambiguous, so the open and focus clocks remain available.

## Design goals

- Keep usage data on the device and support tracking offline as a standard Windows user.
- Record application identity and session times. Exclude keystrokes and screenshots from collection.
- Keep background tracking under 0.5% average CPU and under 50 MB of RAM.

### Initial background measurement

On December 7, 2026, a Debug test host loaded LOCK.IN at commit `1644dbc` in the Windows notification area with the dashboard hidden and a separate SQLite database. After an 8-second warm-up, it took 60 memory samples over 60.34 seconds. The tracker saved activity during the run.

| Metric | Result |
| --- | ---: |
| Average CPU, across 12 logical processors | 0.138% |
| Working set, average / peak sample | 140.49 / 141.27 MiB |
| Private bytes, average / peak sample | 64.39 / 64.77 MiB |

The CPU average was below the target and memory was above it in this run. Working set is physical memory resident for the process, including shared pages. Private bytes measure committed process memory that cannot be shared. The figures include the test host. A longer measurement of the Release executable is pending.
