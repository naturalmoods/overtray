using Overtray.Core.Media;

namespace Overtray.Core.Tests;

public sealed class TrackProgressTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static TrackProgress? At(double position, double ago, bool playing = true, double rate = 1, double start = 0, double end = 200) =>
        TrackProgress.At(
            Now, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), TimeSpan.FromSeconds(position), Now.AddSeconds(-ago), playing, rate);

    [Fact]
    public void Playing_adds_the_time_since_the_report()
    {
        Assert.Equal(new TrackProgress(40, 200), At(30, ago: 10));
        Assert.Equal(new TrackProgress(50, 200), At(30, ago: 10, rate: 2));
    }

    [Fact]
    public void Paused_stays_where_it_was_reported() =>
        Assert.Equal(new TrackProgress(30, 200), At(30, ago: 5000, playing: false));

    [Fact]
    public void Position_is_relative_to_the_start() =>
        Assert.Equal(new TrackProgress(20, 100), At(120, ago: 0, start: 100));

    [Fact]
    public void Position_stays_within_the_track()
    {
        Assert.Equal(new TrackProgress(200, 200), At(195, ago: 10));
        Assert.Equal(new TrackProgress(30, 200), At(30, ago: -10));
    }

    [Fact]
    public void No_length_is_null() => Assert.Null(At(0, ago: 0, end: 0));

    [Fact]
    public void A_report_older_than_the_track_is_null() => Assert.Null(At(30, ago: 201));
}
