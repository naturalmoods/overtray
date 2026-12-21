using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Overtray.Core.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Overtray.App.Windows;

// Art: key of the cover served at /api/media/art/{Art}, null when the player gives none.
// Progress: null when the player reports no usable timeline.
internal sealed record Track(string Title, string Artist, bool Playing, string? Art, TrackProgress? Progress);

// The media session Windows sends the media keys to: whether it plays, and what. Titles are
// never logged.
internal static class NowPlaying
{
    private const ulong MaxArtBytes = 2 * 1024 * 1024;

    private static readonly Lazy<Task<GlobalSystemMediaTransportControlsSessionManager>> Sessions =
        new(() => GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask());

    private static readonly object Gate = new();
    private static (string Key, byte[] Bytes, string Type)? s_art;
    private static int s_failureLogged;

    public static async Task<bool> IsPlayingAsync(ILogger log)
    {
        try
        {
            var session = (await Sessions.Value.ConfigureAwait(false)).GetCurrentSession();
            return session?.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Media playback state not available");
            return false;
        }
    }

    // null when nothing has a session or the player names no title.
    public static async Task<Track?> ReadAsync(ILogger log)
    {
        try
        {
            var session = (await Sessions.Value.ConfigureAwait(false)).GetCurrentSession();
            if (session is null)
                return null;

            var media = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            if (media is null || string.IsNullOrWhiteSpace(media.Title))
                return null;

            var playback = session.GetPlaybackInfo();
            var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var progress = session.GetTimelineProperties() is { } timeline
                ? TrackProgress.At(
                    DateTimeOffset.UtcNow, timeline.StartTime, timeline.EndTime, timeline.Position, timeline.LastUpdatedTime,
                    playing, playback.PlaybackRate ?? 1)
                : null;
            var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{session.SourceAppUserModelId}\n{media.Title}\n{media.Artist}")))[..16];
            return new Track(media.Title, media.Artist ?? "", playing, await ArtAsync(key, media.Thumbnail).ConfigureAwait(false), progress);
        }
        catch (Exception ex)
        {
            // The phone asks every two seconds: one line for a player that keeps failing is enough.
            if (Interlocked.Exchange(ref s_failureLogged, 1) == 0)
                log.LogWarning("Now playing not available: {Type} (0x{HResult:X8})", ex.GetType().Name, ex.HResult);
            return null;
        }
    }

    // The cover of the current track, while its key is still the current one.
    public static (byte[] Bytes, string Type)? Art(string key)
    {
        lock (Gate)
            return s_art is { } art && art.Key == key ? (art.Bytes, art.Type) : null;
    }

    // Read once per track. Players often set the cover a moment after the title, so a missing one
    // is asked again on the next poll.
    private static async Task<string?> ArtAsync(string key, IRandomAccessStreamReference? thumbnail)
    {
        lock (Gate)
        {
            if (s_art?.Key == key)
                return key;
        }

        if (thumbnail is null)
            return null;

        using var stream = await thumbnail.OpenReadAsync().AsTask().ConfigureAwait(false);
        if (stream.Size is 0 or > MaxArtBytes)
            return null;

        var bytes = new byte[stream.Size];
        using (var reader = new DataReader(stream))
        {
            await reader.LoadAsync((uint)stream.Size).AsTask().ConfigureAwait(false);
            reader.ReadBytes(bytes);
        }

        // Sniffed, not taken from the player: the page is served with nosniff.
        string? type = bytes switch
        {
            [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
            [0xFF, 0xD8, ..] => "image/jpeg",
            [0x42, 0x4D, ..] => "image/bmp",
            _ => null,
        };
        if (type is null)
            return null;

        lock (Gate)
            s_art = (key, bytes, type);
        return key;
    }
}
