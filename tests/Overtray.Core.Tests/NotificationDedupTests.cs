using Microsoft.Extensions.Time.Testing;
using Overtray.Core.Notifications;

namespace Overtray.Core.Tests;

public sealed class NotificationDedupTests
{
    private static readonly DateTimeOffset Created = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void New_then_duplicate_then_updated()
    {
        var dedup = new NotificationDedup();

        Assert.Equal(DedupResult.New, dedup.Observe(Item(1, "hello")));
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(Item(1, "hello")));
        Assert.Equal(DedupResult.Updated, dedup.Observe(Item(1, "changed")));
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(Item(1, "changed")));
    }

    [Fact]
    public void Baseline_items_are_never_new()
    {
        var dedup = new NotificationDedup();
        var item = Item(1, "hello");
        dedup.AddBaseline(item);

        Assert.Equal(DedupResult.Duplicate, dedup.Observe(item));

        var changed = item with { Lines = ["changed"] };
        Assert.Equal(DedupResult.Updated, dedup.Observe(changed));
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(changed));
    }

    [Fact]
    public void RetainOnly_forgets_absent_ids()
    {
        var time = new FakeTimeProvider(Created);
        var dedup = new NotificationDedup(time);
        var item = Item(1, "hello");

        Assert.Equal(DedupResult.New, dedup.Observe(item));
        dedup.RetainOnly(new long[] { 1 });
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(item));

        dedup.RetainOnly(Array.Empty<long>());
        Assert.Equal(DedupResult.New, dedup.Observe(item));
    }

    [Fact]
    public void RetainOnly_returns_the_gone_ids_but_not_re_added_content()
    {
        var time = new FakeTimeProvider(Created);
        var dedup = new NotificationDedup(time);

        dedup.AddBaseline(Item(1, "baseline"));
        Assert.Equal(DedupResult.New, dedup.Observe(Item(2, "hello")));
        Assert.Equal(DedupResult.New, dedup.Observe(Item(3, "bye")));
        Assert.Empty(dedup.RetainOnly(new long[] { 1, 2, 3 }));

        // 2 is removed and re-added as 4 with the same content: still on the PC, so not gone.
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(Item(4, "hello")));
        Assert.Equal([1L, 3L], dedup.RetainOnly(new long[] { 4 }).Order());
        Assert.Equal([4L], dedup.RetainOnly(Array.Empty<long>()));
    }

    [Fact]
    public void Same_content_from_a_different_id_is_duplicate_for_ten_seconds()
    {
        var time = new FakeTimeProvider(Created);
        var dedup = new NotificationDedup(time);

        Assert.Equal(DedupResult.New, dedup.Observe(Item(1, "hello")));
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(Item(2, "hello")));

        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(DedupResult.Duplicate, dedup.Observe(Item(3, "hello")));

        time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(DedupResult.New, dedup.Observe(Item(4, "hello")));
    }

    [Fact]
    public void Same_lines_from_a_different_app_is_new()
    {
        var dedup = new NotificationDedup();

        Assert.Equal(DedupResult.New, dedup.Observe(Item(1, "hello")));
        Assert.Equal(DedupResult.New, dedup.Observe(Item(2, "hello") with { App = "Teams" }));
    }

    private static NotificationItem Item(long id, params string[] lines) =>
        new(id, "Outlook", Created, lines);
}
