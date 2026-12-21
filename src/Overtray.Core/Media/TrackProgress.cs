namespace Overtray.Core.Media;

// Where a track is, in seconds.
public sealed record TrackProgress(double Position, double Duration)
{
    // Players report the position now and then, not continuously: while playing, the time since that
    // report is added. null when the player gives no length, or when the report is older than the
    // whole track and so says nothing about where it is now.
    public static TrackProgress? At(
        DateTimeOffset now, TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset reportedAt, bool playing, double rate)
    {
        var duration = (end - start).TotalSeconds;
        if (duration <= 0)
            return null;

        var elapsed = playing ? Math.Max(0, (now - reportedAt).TotalSeconds) * rate : 0;
        if (elapsed > duration)
            return null;

        return new TrackProgress(Math.Clamp((position - start).TotalSeconds + elapsed, 0, duration), duration);
    }
}
