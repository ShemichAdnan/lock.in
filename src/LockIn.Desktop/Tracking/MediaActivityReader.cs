using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Control;

namespace LockIn.Desktop.Tracking;

internal sealed class MediaActivityReader
{
    private GlobalSystemMediaTransportControlsSessionManager? manager;

    public async Task ConnectAsync()
    {
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            manager = null;
        }
    }

    public MediaActivity Read(IReadOnlySet<string> openProcessNames)
    {
        var playing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var video = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manager is null)
        {
            return new(false, playing, video);
        }

        try
        {
            foreach (var session in manager.GetSessions())
            {
                var playback = session.GetPlaybackInfo();
                if (playback?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    continue;
                }

                string name = GetProcessName(session.SourceAppUserModelId);
                if (openProcessNames.Contains(name))
                {
                    playing.Add(name);
                    if (playback.PlaybackType == MediaPlaybackType.Video)
                    {
                        video.Add(name);
                    }
                }
            }
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            playing.Clear();
            video.Clear();
            return new(false, playing, video);
        }

        return new(true, playing, video);
    }

    private static string GetProcessName(string source)
    {
        if (source.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase))
        {
            return "Spotify";
        }
        if (source.StartsWith("Mozilla.Firefox", StringComparison.OrdinalIgnoreCase))
        {
            return "firefox";
        }
        if (source.StartsWith("Microsoft.MicrosoftEdge.Stable_", StringComparison.OrdinalIgnoreCase))
        {
            return "msedge";
        }

        int webAppSuffix = source.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        string appId = webAppSuffix >= 0 ? source[..webAppSuffix] : source;
        return appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? appId[..^4] : appId;
    }
}

internal sealed record MediaActivity(bool IsAvailable, IReadOnlySet<string> Playing, IReadOnlySet<string> Video);
