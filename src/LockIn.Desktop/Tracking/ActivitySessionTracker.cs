namespace LockIn.Desktop.Tracking;

internal sealed class ActivitySessionTracker(TimeProvider clock)
{
    private readonly Dictionary<string, SessionStart> openSessions = new(StringComparer.OrdinalIgnoreCase);

    public ActivitySnapshot Observe(IReadOnlySet<string> openProcessNames)
    {
        long now = clock.GetTimestamp();
        DateTimeOffset startedAt = clock.GetUtcNow();
        var completed = new List<ApplicationSession>();

        foreach (string name in openSessions.Keys.Where(name => !openProcessNames.Contains(name)).ToArray())
        {
            openSessions.Remove(name, out SessionStart start);
            completed.Add(CreateSession(name, start, now));
        }

        foreach (string name in openProcessNames)
        {
            if (!openSessions.ContainsKey(name))
            {
                openSessions.Add(name, new(Guid.NewGuid(), startedAt, now));
            }
        }

        ApplicationSession[] open = openSessions
            .Select(pair => CreateSession(pair.Key, pair.Value, now))
            .ToArray();

        return new(open, completed);
    }

    private ApplicationSession CreateSession(string name, SessionStart start, long now)
    {
        return new(start.Id, name, start.StartedAt, clock.GetElapsedTime(start.Timestamp, now));
    }

    private readonly record struct SessionStart(Guid Id, DateTimeOffset StartedAt, long Timestamp);
}

internal sealed record ApplicationSession(Guid Id, string ProcessName, DateTimeOffset StartedAt, TimeSpan Duration);

internal sealed record ActivitySnapshot(
    IReadOnlyList<ApplicationSession> Open,
    IReadOnlyList<ApplicationSession> Completed);
