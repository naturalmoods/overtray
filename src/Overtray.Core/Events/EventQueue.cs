using System.Security.Cryptography;
using System.Text.Json;
using Overtray.Core.Audio;
using Overtray.Core.Notifications;

namespace Overtray.Core.Events;

public sealed class EventQueue
{
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly int _capacity;
    private readonly TimeSpan _replayWindow;
    private readonly int _historySize;
    private readonly List<PanelEvent> _buffer = [];
    private readonly List<NotificationItem> _history = [];
    private readonly List<Subscription> _subscribers = [];
    private long _seq;
    private AudioState _audio = AudioState.Unavailable;

    public EventQueue(
        TimeProvider? time = null,
        int capacity = 200,
        TimeSpan? replayWindow = null,
        int historySize = 30)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(historySize, 1);
        if (replayWindow < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(replayWindow));

        _time = time ?? TimeProvider.System;
        _capacity = capacity;
        _replayWindow = replayWindow ?? TimeSpan.FromSeconds(60);
        _historySize = historySize;
        InstanceId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    }

    public string InstanceId { get; }

    public long Seq
    {
        get
        {
            lock (_gate)
                return _seq;
        }
    }

    public PanelEvent PublishNotification(NotificationItem item)
    {
        var data = JsonSerializer.Serialize(item, OvertrayJson.Options);

        lock (_gate)
        {
            _history.Insert(0, item);
            if (_history.Count > _historySize)
                _history.RemoveAt(_history.Count - 1);

            return AppendLocked(PanelEventTypes.Notification, data);
        }
    }

    public PanelEvent PublishNotificationUpdate(NotificationItem item)
    {
        var data = JsonSerializer.Serialize(item, OvertrayJson.Options);

        lock (_gate)
        {
            var index = _history.FindIndex(existing => existing.Id == item.Id);
            if (index >= 0)
                _history[index] = item;

            return AppendLocked(PanelEventTypes.NotificationUpdate, data);
        }
    }

    // Marks a history item as gone from the notification center. null when it is not in the
    // history or already marked: the phone only knows the history, so there is nothing to tell it.
    public PanelEvent? PublishNotificationDismissed(long id)
    {
        var data = JsonSerializer.Serialize(new { id }, OvertrayJson.Options);

        lock (_gate)
        {
            var index = _history.FindIndex(existing => existing.Id == id);
            if (index < 0 || _history[index].Dismissed)
                return null;

            _history[index] = _history[index] with { Dismissed = true };
            return AppendLocked(PanelEventTypes.NotificationDismissed, data);
        }
    }

    public PanelEvent PublishAudio(AudioState state)
    {
        var data = JsonSerializer.Serialize(state, OvertrayJson.Options);

        lock (_gate)
        {
            _audio = state;
            return AppendLocked(PanelEventTypes.Audio, data);
        }
    }

    public StateSnapshot GetState()
    {
        lock (_gate)
            return new StateSnapshot(InstanceId, _seq, _history.ToArray(), _audio);
    }

    public Subscription Subscribe(long? lastEventId)
    {
        lock (_gate)
        {
            IReadOnlyList<PanelEvent> replay = [];
            var needsReset = false;

            if (lastEventId is long last)
            {
                if (last > _seq)
                {
                    needsReset = true;
                }
                else if (last < _seq)
                {
                    var candidates = _buffer.SkipWhile(evt => evt.Seq <= last).ToArray();
                    var cutoff = _time.GetUtcNow() - _replayWindow;

                    // A short list means capacity evicted part of the range; an old first
                    // event means the replay window already passed it.
                    if (candidates.Length != _seq - last || candidates[0].At < cutoff)
                        needsReset = true;
                    else
                        replay = candidates;
                }
            }

            var subscription = new Subscription(this, replay, needsReset);
            _subscribers.Add(subscription);
            return subscription;
        }
    }

    internal void Unsubscribe(Subscription subscription)
    {
        lock (_gate)
            _subscribers.Remove(subscription);
    }

    private PanelEvent AppendLocked(string type, string data)
    {
        var panelEvent = new PanelEvent(++_seq, type, data, _time.GetUtcNow());
        _buffer.Add(panelEvent);

        while (_buffer.Count > _capacity)
            _buffer.RemoveAt(0);

        var cutoff = panelEvent.At - _replayWindow;
        if (_buffer.Count > 0 && _buffer[0].At < cutoff)
            _buffer.RemoveAll(evt => evt.At < cutoff);

        foreach (var subscriber in _subscribers)
            subscriber.Writer.TryWrite(panelEvent);

        return panelEvent;
    }
}
