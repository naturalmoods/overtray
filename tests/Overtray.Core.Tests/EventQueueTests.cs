using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Overtray.Core.Audio;
using Overtray.Core.Events;
using Overtray.Core.Notifications;

namespace Overtray.Core.Tests;

public sealed class EventQueueTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Sequence_is_monotonic_and_event_time_comes_from_time_provider()
    {
        var time = new FakeTimeProvider(Start);
        var queue = new EventQueue(time);

        var first = queue.PublishNotification(Item(1));
        time.Advance(TimeSpan.FromSeconds(5));
        var second = queue.PublishAudio(AudioState.Unavailable);

        Assert.Equal(1, first.Seq);
        Assert.Equal(2, second.Seq);
        Assert.Equal(2, queue.Seq);
        Assert.Equal(Start, first.At);
        Assert.Equal(Start.AddSeconds(5), second.At);
    }

    [Fact]
    public void Instance_id_is_32_lowercase_hex_characters()
    {
        var queue = new EventQueue();

        Assert.Matches("^[0-9a-f]{32}$", queue.InstanceId);
    }

    [Fact]
    public void History_is_newest_first_and_capped_at_its_size()
    {
        var queue = new EventQueue(historySize: 5);
        for (var id = 1; id <= 6; id++)
            queue.PublishNotification(Item(id, $"line {id}"));

        var notifications = queue.GetState().Notifications;

        Assert.Equal(new long[] { 6, 5, 4, 3, 2 }, notifications.Select(item => item.Id));
    }

    [Fact]
    public void History_keeps_thirty_by_default()
    {
        var queue = new EventQueue();
        for (var id = 1; id <= 31; id++)
            queue.PublishNotification(Item(id, $"line {id}"));

        Assert.Equal(30, queue.GetState().Notifications.Count);
    }

    [Fact]
    public void Notification_update_replaces_item_in_history()
    {
        var queue = new EventQueue();
        queue.PublishNotification(Item(1, "old"));
        queue.PublishNotification(Item(2, "other"));

        var update = queue.PublishNotificationUpdate(Item(1, "new"));

        Assert.Equal(PanelEventTypes.NotificationUpdate, update.Type);
        var state = queue.GetState();
        // Newest first: the update replaces in place and does not move the item.
        Assert.Equal(new long[] { 2, 1 }, state.Notifications.Select(item => item.Id));
        Assert.Equal(new[] { "new" }, state.Notifications[1].Lines);
        Assert.Equal(3, state.Seq);
    }

    [Fact]
    public void Audio_defaults_to_unavailable_and_publish_updates_state()
    {
        var queue = new EventQueue();

        var initial = queue.GetState().Audio;
        Assert.False(initial.Available);
        Assert.Null(initial.DefaultId);
        Assert.Empty(initial.Devices);

        var audio = new AudioState(true, "speakers", [new AudioDevice("speakers", "Speakers")]);
        var audioEvent = queue.PublishAudio(audio);

        Assert.Equal(PanelEventTypes.Audio, audioEvent.Type);
        var current = queue.GetState().Audio;
        Assert.True(current.Available);
        Assert.Equal("speakers", current.DefaultId);
        Assert.Equal("Speakers", Assert.Single(current.Devices).Name);
    }

    [Fact]
    public void Subscribe_without_last_event_id_replays_nothing()
    {
        var queue = new EventQueue();
        queue.PublishNotification(Item(1));

        using var subscription = queue.Subscribe(null);

        Assert.Empty(subscription.Replay);
        Assert.False(subscription.NeedsReset);
    }

    [Fact]
    public void Subscribe_replays_events_after_last_event_id()
    {
        var queue = new EventQueue();
        queue.PublishNotification(Item(1));
        queue.PublishNotification(Item(2));
        queue.PublishNotification(Item(3));

        using var subscription = queue.Subscribe(1);

        Assert.False(subscription.NeedsReset);
        Assert.Equal(new long[] { 2, 3 }, subscription.Replay.Select(evt => evt.Seq));

        using var upToDate = queue.Subscribe(3);
        Assert.False(upToDate.NeedsReset);
        Assert.Empty(upToDate.Replay);
    }

    [Fact]
    public void Subscribe_reports_reset_when_last_event_id_is_ahead()
    {
        var queue = new EventQueue();
        queue.PublishNotification(Item(1));

        using var subscription = queue.Subscribe(5);

        Assert.True(subscription.NeedsReset);
        Assert.Empty(subscription.Replay);
    }

    [Fact]
    public void Subscribe_reports_reset_when_capacity_evicted_events()
    {
        var queue = new EventQueue(capacity: 3);
        for (var id = 1; id <= 5; id++)
            queue.PublishNotification(Item(id));

        using var gap = queue.Subscribe(1);
        Assert.True(gap.NeedsReset);
        Assert.Empty(gap.Replay);

        using var complete = queue.Subscribe(2);
        Assert.False(complete.NeedsReset);
        Assert.Equal(new long[] { 3, 4, 5 }, complete.Replay.Select(evt => evt.Seq));
    }

    [Fact]
    public void Subscribe_reports_reset_when_events_are_older_than_replay_window()
    {
        var time = new FakeTimeProvider(Start);
        var queue = new EventQueue(time);
        queue.PublishNotification(Item(1));
        time.Advance(TimeSpan.FromSeconds(30));
        queue.PublishNotification(Item(2));
        time.Advance(TimeSpan.FromSeconds(31)); // Seq 1 is 61 s old, Seq 2 is 31 s old.

        using var tooOld = queue.Subscribe(0);
        Assert.True(tooOld.NeedsReset);
        Assert.Empty(tooOld.Replay);

        using var partial = queue.Subscribe(1);
        Assert.False(partial.NeedsReset);
        Assert.Equal(new long[] { 2 }, partial.Replay.Select(evt => evt.Seq));
    }

    [Fact]
    public void Replay_and_live_events_are_contiguous()
    {
        var queue = new EventQueue();
        queue.PublishNotification(Item(1));
        queue.PublishNotification(Item(2));

        using var subscription = queue.Subscribe(1);
        var replay = subscription.Replay.Select(evt => evt.Seq).ToList();

        var live1 = queue.PublishNotification(Item(3));
        var live2 = queue.PublishAudio(AudioState.Unavailable);

        Assert.True(subscription.Events.TryRead(out var received1));
        Assert.Same(live1, received1);
        Assert.True(subscription.Events.TryRead(out var received2));
        Assert.Same(live2, received2);
        Assert.False(subscription.Events.TryRead(out _));

        Assert.Equal(new long[] { 2, 3, 4 }, replay.Concat(new[] { live1.Seq, live2.Seq }));
    }

    [Fact]
    public void Dispose_completes_events()
    {
        var queue = new EventQueue();
        var subscription = queue.Subscribe(null);

        subscription.Dispose();
        subscription.Dispose();

        Assert.True(subscription.Events.Completion.IsCompleted);
        Assert.False(subscription.Events.TryRead(out _));

        queue.PublishNotification(Item(1));
        Assert.Equal(1, queue.Seq);
    }

    [Fact]
    public void Dismissed_marks_the_history_item_once()
    {
        var queue = new EventQueue();
        queue.PublishNotification(Item(1, "first"));
        queue.PublishNotification(Item(2, "second"));

        var dismissed = queue.PublishNotificationDismissed(1);

        Assert.NotNull(dismissed);
        Assert.Equal(PanelEventTypes.NotificationDismissed, dismissed.Type);
        Assert.Equal("""{"id":1}""", dismissed.Data);
        Assert.Equal([false, true], queue.GetState().Notifications.Select(item => item.Dismissed));

        // Already dismissed, or never in the history: nothing to tell the phone.
        Assert.Null(queue.PublishNotificationDismissed(1));
        Assert.Null(queue.PublishNotificationDismissed(99));
        Assert.Equal(dismissed.Seq, queue.Seq);
    }

    [Fact]
    public void Json_options_use_camel_case_and_iso_time()
    {
        var item = new NotificationItem(
            7,
            "Teams",
            new DateTimeOffset(2026, 12, 5, 19, 41, 3, TimeSpan.Zero),
            ["Anna", "Hi"]);

        Assert.Equal(
            """{"id":7,"app":"Teams","time":"2026-12-05T19:41:03+00:00","lines":["Anna","Hi"],"iconId":null,"dismissed":false}""",
            JsonSerializer.Serialize(item, OvertrayJson.Options));

        var audio = new AudioState(true, "dev-1", [new AudioDevice("dev-1", "Speakers")], 0.5f, true);
        Assert.Equal(
            """{"available":true,"defaultId":"dev-1","devices":[{"id":"dev-1","name":"Speakers"}],"volume":0.5,"muted":true}""",
            JsonSerializer.Serialize(audio, OvertrayJson.Options));
        Assert.Equal(
            """{"available":false,"defaultId":null,"devices":[],"volume":0,"muted":false}""",
            JsonSerializer.Serialize(AudioState.Unavailable, OvertrayJson.Options));
        Assert.Equal(
            """{"state":"new"}""",
            JsonSerializer.Serialize(new { state = DedupResult.New }, OvertrayJson.Options));
    }

    [Fact]
    public void Event_data_round_trips_with_queue_json_options()
    {
        var queue = new EventQueue();

        var item = Item(4, "hello");
        var notification = queue.PublishNotification(item);
        var parsedItem = JsonSerializer.Deserialize<NotificationItem>(notification.Data, OvertrayJson.Options)!;
        Assert.Equal(item.Id, parsedItem.Id);
        Assert.Equal(item.App, parsedItem.App);
        Assert.Equal(item.Time, parsedItem.Time);
        Assert.Equal(item.Lines, parsedItem.Lines);

        var audio = new AudioState(true, "dev-1", [new AudioDevice("dev-1", "Speakers")], 0.25f, true);
        var audioEvent = queue.PublishAudio(audio);
        var parsedAudio = JsonSerializer.Deserialize<AudioState>(audioEvent.Data, OvertrayJson.Options)!;
        Assert.Equal(audio.Available, parsedAudio.Available);
        Assert.Equal(audio.DefaultId, parsedAudio.DefaultId);
        Assert.Equal(audio.Volume, parsedAudio.Volume);
        Assert.Equal(audio.Muted, parsedAudio.Muted);
        Assert.Equal(
            audio.Devices.Select(device => (device.Id, device.Name)),
            parsedAudio.Devices.Select(device => (device.Id, device.Name)));
    }

    private static NotificationItem Item(long id, params string[] lines) =>
        new(id, "Outlook", Start, lines);
}
