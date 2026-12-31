using Microsoft.Extensions.Time.Testing;
using Overtray.Core.Notifications;

namespace Overtray.Core.Tests;

public sealed class BurstLimiterTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Allows_ten_per_window_then_suppresses()
    {
        var time = new FakeTimeProvider(Start);
        var limiter = new BurstLimiter(time: time);

        for (var i = 0; i < 10; i++)
            Assert.True(limiter.TryAcquire("Outlook"));

        Assert.False(limiter.TryAcquire("Outlook"));
        Assert.Empty(limiter.DrainSuppressed());
        Assert.True(limiter.HasSuppressed);

        time.Advance(TimeSpan.FromSeconds(10));
        var suppressed = Assert.Single(limiter.DrainSuppressed());
        Assert.False(limiter.HasSuppressed);
        Assert.Equal("Outlook", suppressed.App);
        Assert.Equal(1, suppressed.Count);
        Assert.Empty(limiter.DrainSuppressed());
    }

    [Fact]
    public void New_window_allows_requests_again()
    {
        var time = new FakeTimeProvider(Start);
        var limiter = new BurstLimiter(time: time);

        for (var i = 0; i < 10; i++)
            Assert.True(limiter.TryAcquire("Outlook"));
        Assert.False(limiter.TryAcquire("Outlook"));

        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(1, Assert.Single(limiter.DrainSuppressed()).Count);

        for (var i = 0; i < 10; i++)
            Assert.True(limiter.TryAcquire("Outlook"));
        Assert.False(limiter.TryAcquire("Outlook"));
    }

    [Fact]
    public void Apps_are_independent_and_case_insensitive()
    {
        var time = new FakeTimeProvider(Start);
        var limiter = new BurstLimiter(time: time);

        for (var i = 0; i < 10; i++)
            Assert.True(limiter.TryAcquire("Outlook"));

        Assert.True(limiter.TryAcquire("Teams"));
        Assert.False(limiter.TryAcquire("OUTLOOK"));
        Assert.True(limiter.TryAcquire("TEAMS"));

        time.Advance(TimeSpan.FromSeconds(10));
        var suppressed = Assert.Single(limiter.DrainSuppressed());
        Assert.Equal("Outlook", suppressed.App);
        Assert.Equal(1, suppressed.Count);
    }
}
